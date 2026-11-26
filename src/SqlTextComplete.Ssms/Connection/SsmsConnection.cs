using System;
using System.Collections.Specialized;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.Text.Editor;
using SqlTextComplete.Ssms.Infrastructure;

namespace SqlTextComplete.Ssms.Connection
{
    /// <summary>Conexão da janela de consulta. Não guarda a string de conexão em texto; só sabe criar conexões.</summary>
    internal sealed class ConnectionDescriptor
    {
        private readonly Func<string, IDbConnection> _factory;

        public ConnectionDescriptor(string key, string server, string database, Func<string, IDbConnection> factory)
        {
            Key = key;
            Server = server;
            Database = database;
            _factory = factory;
        }

        /// <summary>Identifica servidor + login (sem senha). Usado como chave de cache.</summary>
        public string Key { get; }
        public string Server { get; }
        public string Database { get; }

        public IDbConnection Create(string database) => _factory(database);
    }

    /// <summary>
    /// Obtém a conexão da janela de consulta ativa via reflexão sobre APIs internas do SSMS
    /// (ServiceCache.ScriptFactory.CurrentlyActiveWndConnectionInfo). Não há dependência de compilação
    /// dessas DLLs; se a API mudar numa versão futura do SSMS, a extensão segue funcionando só com palavras-chave.
    /// </summary>
    internal sealed class ConnectionTracker
    {
        private static Type _serviceCache, _scriptFactory, _uiConnUtil;
        private static bool _typesResolved, _loggedFailure;
        private readonly ConditionalWeakTable<ITextView, ConnectionDescriptor> _perView = new ConditionalWeakTable<ITextView, ConnectionDescriptor>();

        /// <summary>Deve ser chamado na thread de UI (no início da completação).</summary>
        public ConnectionDescriptor GetForView(ITextView view)
        {
            var c = TryGetActive();
            if (c != null)
            {
                _perView.Remove(view);
                _perView.Add(view, c);
                return c;
            }
            return _perView.TryGetValue(view, out var last) ? last : null;
        }

        private static Type FindType(string fullName, string assemblyName)
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName);
            if (asm == null)
            {
                try { asm = Assembly.Load(assemblyName); } catch { return null; }
            }
            return asm?.GetType(fullName, throwOnError: false);
        }

        private static object Prop(object o, string name) =>
            o?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(o);

        private static ConnectionDescriptor TryGetActive()
        {
            try
            {
                if (!_typesResolved)
                {
                    _serviceCache = FindType("Microsoft.SqlServer.Management.UI.VSIntegration.ServiceCache", "SqlPackageBase");
                    _scriptFactory = FindType("Microsoft.SqlServer.Management.UI.VSIntegration.Editors.IScriptFactory", "SqlWorkbench.Interfaces");
                    _uiConnUtil = FindType("Microsoft.SqlServer.Management.UI.ConnectionDlg.UIConnectionInfoUtil", "ConnectionDlg");
                    _typesResolved = _serviceCache != null && _scriptFactory != null;
                    if (!_typesResolved)
                    {
                        LogOnce("APIs do SSMS para obter a conexão não encontradas; somente palavras-chave serão sugeridas.");
                        return null;
                    }
                }

                var sf = _serviceCache.GetProperty("ScriptFactory", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                if (sf == null) return null;
                var wnd = _scriptFactory.GetProperty("CurrentlyActiveWndConnectionInfo")?.GetValue(sf);
                var ui = Prop(wnd, "UIConnectionInfo");
                if (ui == null) return null;

                string server = Prop(ui, "ServerName") as string;
                if (string.IsNullOrEmpty(server)) return null;
                string user = Prop(ui, "UserName") as string ?? "";
                int auth = Prop(ui, "AuthenticationType") is int a ? a : -1;

                string database = null;
                var getDb = _uiConnUtil?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "GetDatabaseName" && m.GetParameters().Length == 1);
                if (getDb != null) database = getDb.Invoke(null, new[] { ui }) as string;
                if (string.IsNullOrEmpty(database) && Prop(ui, "AdvancedOptions") is NameValueCollection adv)
                    database = adv["DATABASE"];

                // Preferência: o próprio SSMS monta a conexão (suporta Windows, SQL, Entra ID/tokens)
                object core = null;
                var getCore = _uiConnUtil?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "GetCoreConnectionInfo" && m.GetParameters().Length == 2);
                if (getCore != null)
                {
                    try { core = getCore.Invoke(null, new object[] { ui, false }); }
                    catch (Exception ex) { Log.Error("GetCoreConnectionInfo", ex.InnerException ?? ex); }
                }

                Func<string, IDbConnection> factory;
                if (core != null)
                {
                    var gate = new object();
                    var dbProp = core.GetType().GetProperty("DatabaseName");
                    var create = core.GetType().GetMethod("CreateConnectionObject", Type.EmptyTypes);
                    // "core" é compartilhado: guarda o banco original para restaurá-lo quando o pedido não indicar banco,
                    // senão uma carga anterior de OutroBanco "vazaria" para o banco padrão
                    var originalDb = dbProp?.GetValue(core) as string;
                    factory = db =>
                    {
                        lock (gate)
                        {
                            dbProp?.SetValue(core, string.IsNullOrEmpty(db) ? originalDb : db);
                            return (IDbConnection)create.Invoke(core, null);
                        }
                    };
                }
                else
                {
                    // Reserva: System.Data.SqlClient (Windows ou SQL auth). A senha só é lida aqui, nunca registrada.
                    // O certificado do servidor É validado, a menos que a própria conexão do SSMS confie nele.
                    var uiRef = ui;
                    bool trustCert = false;
                    var getTrust = _uiConnUtil?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .FirstOrDefault(m => m.Name == "GetTrustServerCertificate" && m.GetParameters().Length == 1);
                    if (getTrust != null)
                    {
                        try { trustCert = getTrust.Invoke(null, new[] { ui }) is bool tb && tb; }
                        catch { trustCert = false; }
                    }
                    factory = db =>
                    {
                        var b = new System.Data.SqlClient.SqlConnectionStringBuilder
                        {
                            DataSource = server,
                            InitialCatalog = db ?? "",
                            ApplicationName = "SQL Text Complete",
                            ConnectTimeout = 15,
                            Encrypt = true,
                            TrustServerCertificate = trustCert,
                        };
                        if (auth == 0) b.IntegratedSecurity = true;
                        else
                        {
                            b.UserID = user;
                            b.Password = Prop(uiRef, "Password") as string ?? "";
                        }
                        return new System.Data.SqlClient.SqlConnection(b.ConnectionString);
                    };
                }

                return new ConnectionDescriptor(server.ToUpperInvariant() + "|" + user.ToUpperInvariant() + "|" + auth, server, database, factory);
            }
            catch (Exception ex)
            {
                if (!_loggedFailure)
                {
                    _loggedFailure = true;
                    Log.Error("Obter conexão ativa", ex);
                }
                return null;
            }
        }

        private static void LogOnce(string msg)
        {
            if (_loggedFailure) return;
            _loggedFailure = true;
            Log.Info(msg);
        }
    }
}
