using System;
using System.Data;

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

        /// <summary>
        /// Abre uma conexão no banco indicado. SEGURANÇA: <paramref name="database"/> deve ser o banco da própria janela
        /// ou um nome confirmado na lista de bancos do servidor (veja <see cref="RequestMetadataProvider"/>), nunca texto
        /// do script sem validação.
        /// </summary>
        public IDbConnection Create(string database)
        {
            if (!IsPlausibleDatabaseName(database))
                throw new ArgumentException("Nome de banco inválido.", nameof(database));
            return _factory(database);
        }

        /// <summary>Defesa extra: vazio (= banco padrão) ou até 128 caracteres sem caracteres de controle.</summary>
        public static bool IsPlausibleDatabaseName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return true;
            if (name.Length > 128)
                return false;
            foreach (var c in name)
                if (char.IsControl(c)) return false;
            return true;
        }
    }
}
