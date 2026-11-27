<p align="center"><img src="assets/icon.png" width="112" alt="SQL Text Complete"></p>

# SQL Text Complete

Extensão leve para o **SQL Server Management Studio 22** (SQL Server 2008 a 2025) que completa o T‑SQL enquanto você digita, com snippets, expansão de `SELECT *`, maiúsculas automáticas de palavras‑chave e formatação.

Uma única DLL (~215 KB), sem dependências de terceiros, sem telemetria. O ícone é gerado por `tools/icon/Build-Icon.ps1`.

## Recursos

**Completação de código sensível ao contexto**

| Onde você está | O que aparece |
|---|---|
| `FROM` / `JOIN` / `APPLY` | tabelas, views, sinônimos, funções de tabela, CTEs, `#temp`, `@tabela`, schemas e bancos. A tabela é inserida **com alias automático** (`Customers c`, `SalesOrderHeader soh`) |
| `JOIN ... ON` | **condição de JOIN pronta** a partir das chaves estrangeiras (`o.CustomerId = c.Id`), com heurística por nome quando não há FK |
| `SELECT`, `WHERE`, `GROUP BY`, `ORDER BY`, `SET`... | colunas das tabelas da instrução (mesmo que o `FROM` venha depois do cursor). Colunas ambíguas saem qualificadas (`o.OrderId`). Também aliases, funções internas e do usuário, e palavras‑chave |
| `alias.` / `tabela.` | colunas da tabela, mais o item `*` que insere todas as colunas |
| `schema.` / `banco.` / `banco.schema.` | objetos do schema; schemas do banco (consultas entre bancos) |
| `EXEC` | procedures (inclusive `sp_*` do sistema); depois do nome, os **parâmetros que ainda faltam** (`@Param = `) |
| `INSERT INTO t (` | colunas da tabela, mais o item que insere todas as colunas graváveis (sem identity/computadas) |
| `DECLARE @x `, `CAST(... AS `, `CREATE TABLE (col ` | tipos de dados, inclusive os tipos do usuário |
| `@` | variáveis declaradas no lote e variáveis de sistema (`@@ROWCOUNT`...) |
| `USE ` | bancos do servidor |
| `WITH (` | dicas de tabela (`NOLOCK`, `UPDLOCK`...) |

Também entende colunas de **CTEs**, **subconsultas** (`(SELECT ...) d`), **tabelas temporárias** (`CREATE TABLE #t` / `SELECT ... INTO #t`) e **variáveis de tabela**, e respeita `USE banco` no script e a separação por `GO`.

**Filtro inteligente:** prefixo, iniciais/CamelCase (`cid` → `CustomerId`, `soh` → `SalesOrderHeader`) e "contém". Os filtros na base da lista são Colunas, Tabelas, Rotinas, Palavras‑chave e Snippets.

**Reabrir a lista:** `Ctrl+Espaço` (ou `Ctrl+J`) abre a lista na palavra onde o cursor está, no meio ou no fim dela, por exemplo depois de clicar em outro lugar e voltar. A lista sempre aparece, mesmo com um único item, e o item escolhido substitui a palavra inteira.

**Confirmação:** `Tab`/`Enter` confirmam. Os caracteres `.` `,` `(` `)` `;` `=` também confirmam, mas só quando faz sentido para o tipo do item. Por exemplo, `.` confirma uma tabela ou um alias, nunca uma palavra‑chave. Em posições onde você provavelmente digita um nome novo (alias, nome de coluna), nada fica pré‑selecionado com força.

**Snippets:** digite o atalho e confirme. Alguns exemplos:

`ssf` → `SELECT * FROM` · `sst` → `SELECT TOP 100 * FROM` · `scf` → `SELECT COUNT(*) FROM` · `ii` → `INSERT INTO ... VALUES` · `upd` · `del` · `ij`/`lj` (JOINs) · `btc` (TRY/CATCH) · `tran` (transação com TRY/CATCH) · `ife`/`ifne` · `cte` · `cas` · `rn` (ROW_NUMBER) · `crp`/`crv`/`crf`/`crt` (CREATE OR ALTER ...) · `tt` (#temp) · `cur` (cursor) · `dti` (DROP TABLE IF EXISTS).

Você pode criar os seus no `settings.json`.

**Edição**

- **`SELECT *` + `Tab`** troca o `*` (ou `alias.*`) pela lista de colunas.
- **Palavras‑chave em maiúsculas enquanto digita** (`select` → `SELECT` ao digitar espaço, Enter, `(`, `,`...). Nunca mexe em strings, comentários, `[colchetes]` ou `alias.coluna`.
- **Formatar documento** (`Ctrl+K, Ctrl+D`) e **formatar seleção** (`Ctrl+K, Ctrl+F`). Quebra as cláusulas, põe uma coluna por linha, coloca `AND`/`OR` em linha nova, indenta subconsultas e `BEGIN/END`, padroniza a caixa e os espaços. **Garantia:** antes de aplicar, a extensão confere que o resultado tem exatamente os mesmos tokens do original (só espaços e a caixa das palavras‑chave mudam). Se algo diferente fosse alterado, a formatação é cancelada. Um único `Ctrl+Z` desfaz tudo.

## Menu

**Ferramentas > SQL Text Complete**:

| Item | O que faz |
|---|---|
| **Pausar / Ativar** | liga ou desliga a extensão na hora (o item mostra o estado atual) |
| **Recarregar metadados** | limpa o cache depois de criar ou alterar tabelas; a próxima sugestão já busca do servidor |
| **Configurações...** | abre o `settings.json` no próprio SSMS; ao salvar, já vale |
| **Abrir log** | abre o `log.txt` |
| **Desinstalar...** | remove a extensão (pede permissão de Administrador); ela deixa de carregar na próxima abertura do SSMS e o IntelliSense nativo é devolvido |

O menu não carrega nada na abertura do SSMS: o código dele só roda no primeiro clique. Para criar atalhos, vá em *Ferramentas > Opções > Ambiente > Teclado* e procure por `SqlTextComplete`.

**Ctrl+Shift+R** (o atalho nativo "Atualizar Cache Local" do SSMS) também recarrega os metadados da extensão. A extensão não cria um atalho concorrente: ela escuta o próprio comando do SSMS no editor SQL, limpa o cache dela e repassa o comando, que atualiza o IntelliSense nativo se ele estiver ligado. Funciona também com o IntelliSense nativo desligado e com qualquer outro atalho que você tenha associado a esse comando.

## Requisitos e compatibilidade

- **Editor:** SSMS 22 (x64). O SSMS 21 e anteriores não são suportados, porque usam outra versão do editor.
- **Servidor:** SQL Server **2008 / 2008 R2 até 2025**. As consultas de catálogo usam só recursos que já existem no 2008. A extensão lê a versão do servidor e o **nível de compatibilidade do banco** e **só sugere o que funciona ali**:
  - **Equivalentes para o SQL 2008:** num banco antigo, ao digitar uma função moderna aparece o equivalente que funciona lá, já com o cursor no lugar certo:

    | Você digita | Num banco 2008 é inserido |
    |---|---|
    | `IIF`, `CHOOSE` | `CASE WHEN ... THEN ... ELSE ... END` |
    | `CONCAT`, `CONCAT_WS` | `ISNULL(CAST(...)) + ...`, `STUFF(ISNULL(', ' + ...))` |
    | `STRING_AGG` | `STUFF((SELECT ', ' + ... FOR XML PATH(''), TYPE).value(...), 1, 2, '')` |
    | `STRING_SPLIT` | divisão via XML (`CROSS APPLY ... nodes('/i')`) |
    | `TRIM`, `TRANSLATE` | `LTRIM(RTRIM(...))`, `REPLACE` encadeado |
    | `FORMAT`, `PARSE`, `TRY_PARSE` | `CONVERT` com estilo (103, 120...) |
    | `TRY_CONVERT`, `TRY_CAST` | `CASE WHEN ISNUMERIC(...) = 1 THEN CONVERT(...) END` |
    | `EOMONTH`, `DATEFROMPARTS`, `DATETRUNC` | `DATEADD`/`DATEDIFF` |
    | `LAG`, `LEAD`, `FIRST_VALUE`, `LAST_VALUE` | subconsulta `TOP 1` |
    | `GREATEST`, `LEAST` | `MAX`/`MIN` sobre `VALUES` |
    | `GENERATE_SERIES` | `ROW_NUMBER()` sobre `sys.all_objects` |
    | `THROW`, `DROP TABLE IF EXISTS`, `CREATE OR ALTER` | `RAISERROR`, `IF OBJECT_ID(...)`, `CREATE` |

    Todos foram executados num SQL Server 2008 R2 real com resultados corretos. Os que usam XML (`STRING_AGG` e `STRING_SPLIT`) exigem `SET QUOTED_IDENTIFIER ON`, que é o padrão do SSMS.
  - **Sem equivalente possível** (JSON, `REGEXP_*`, vetores): a função não é sugerida num banco antigo.
  - **Snippets:** `tran`, `btc`, `crp`, `crv`, `crf` e `dti` têm variantes para o 2008.
- **Para compilar:** .NET SDK 8 ou superior. Não precisa de Visual Studio.

### Validação contra um servidor real

`tools/MetadataProbe` roda o carregador de metadados **real** da extensão contra um servidor. Para cada banco, ele:

- exercita o motor com as tabelas, FKs e procedures existentes;
- formata todas as procedures, views e funções e confere que nenhum token muda.

Tudo é somente leitura.

```powershell
dotnet build tools\MetadataProbe -c Release
$env:SQLTC_USER = 'usuario'; $env:SQLTC_PASSWORD = '...'   # omita para usar autenticação do Windows
.\tools\MetadataProbe\bin\Release\net472\MetadataProbe.exe localhost
```

Resultados em servidores reais, com bancos de até cerca de 900 tabelas e 9.400 colunas:

| Servidor | Bancos | Carga dos metadados | Completações | Formatador |
|---|---|---|---|---|
| SQL Server 2008 R2 (v10, compat 100) | 27 | 50–866 ms por banco | 2.705, zero erros, ~0,4 ms em média | 1.263 módulos sem divergência |
| SQL Server 2025 (v17, compat 100 a 170) | 21 | 206–652 ms por banco | 1.440, zero erros, ~0,3 ms em média | 530 módulos sem divergência |

No 2025, os bancos em compatibilidade 100 recebem só sugestões compatíveis com o 2008. Os bancos em compatibilidade 160/170 recebem `STRING_SPLIT`, `CREATE OR ALTER` e, no 170, `REGEXP_*`.

## Instalar

**Jeito fácil:** execute o **`SqlTextCompleteSetup.exe`** (um único arquivo, ~245 KB). Ele:

- mostra o SSMS 22 encontrado e a versão instalada;
- tem os botões **Instalar/Atualizar**, **Remover**, **Procurar SSMS...** e **Fechar**;
- traz a opção **"Desativar o IntelliSense nativo do SSMS (recomendado)"**, já marcada.

O Windows só pede permissão de Administrador ao clicar em Instalar ou Remover. Feche o SSMS antes de instalar. A extensão também aparece em *Programas e Recursos*, onde pode ser removida.

Sobre o IntelliSense nativo:

- A opção é por usuário. A própria extensão a aplica, pela API de configurações do SSMS, na primeira vez que cada usuário abre uma consulta, e não insiste se você religar depois.
- **Pausar** no menu religa o IntelliSense nativo, e **Ativar** desliga de novo. Desinstalar pelo menu também o devolve.

Linha de comando: `SqlTextCompleteSetup.exe /install /quiet [/keepnative]` e `SqlTextCompleteSetup.exe /uninstall /quiet`. Os códigos de saída são: 0 ok, 1 erro, 2 SSMS 22 não encontrado, 3 feche o SSMS, 5 precisa de Administrador.

> O executável não é assinado digitalmente, então o Windows SmartScreen pode avisar "editor desconhecido" (*Mais informações > Executar assim mesmo*). Ao distribuir, publique o SHA256 que o `build.ps1` mostra, para quem quiser conferir.

## Compilar

```powershell
.\build.ps1
```

Roda os testes e gera:

- `artifacts\SqlTextCompleteSetup.exe`, o instalador para enviar;
- `artifacts\SqlTextComplete\`;
- `artifacts\SqlTextComplete.vsix`.

Também dá para instalar pelos scripts, com o SSMS **fechado** e um PowerShell **como Administrador**: `.\install.ps1` (opcional `-KeepNativeIntelliSense`) e `.\uninstall.ps1`. Se o SSMS estiver em outro lugar, use `-SsmsIdeDir "...\Release\Common7\IDE"`.

## Configuração

`%APPDATA%\SqlTextComplete\settings.json` é criado na primeira execução e relido automaticamente quando você o salva:

```json
{
  "enabled": true,
  "keywordCase": "Upper",
  "uppercaseKeywordsWhileTyping": true,
  "autoAlias": true,
  "alwaysQualifyWithSchema": false,
  "expandStarOnTab": true,
  "loadDatabaseMetadata": true,
  "metadataCacheSeconds": 180,
  "formatter": true,
  "indentSize": 4,
  "useTabs": false,
  "selectColumnsOnNewLines": true,
  "snippets": [
    { "shortcut": "sw", "text": "SELECT * FROM $|$ WITH (NOLOCK)", "description": "SELECT com NOLOCK" }
  ]
}
```

`keywordCase` aceita `Upper`, `Lower` ou `AsTyped`. Nos snippets, `$|$` marca onde o cursor fica e `\n` quebra a linha, respeitando a indentação.

## Segurança e privacidade

- **Somente leitura:** a extensão só executa consultas **fixas** no catálogo (`sys.objects`, `sys.columns`, `sys.foreign_keys`...), com `SET LOCK_TIMEOUT` curto e `READ UNCOMMITTED` para nunca bloquear nada. **Nenhum texto do seu script é enviado ao servidor.** O único valor variável (um `object_id`) vai como parâmetro.
- **Usa a conexão que você já abriu no SSMS** (Windows, SQL ou Microsoft Entra ID). Não pede nem grava credenciais. Strings de conexão e senhas nunca são gravadas em log.
- **Script não confiável não redireciona a conexão:** nomes de banco vindos do texto (`USE x`, `x.dbo.T`) só são usados se existirem na lista de bancos do próprio servidor. Um `.sql` malicioso não consegue injetar parâmetros de conexão nem levar suas credenciais a outro servidor.
- **Instalação mínima:**
  - O instalador e o `install.ps1` só escrevem na pasta `Extensions\SqlTextComplete` do SSMS e na entrada de *Programas e Recursos*: a DLL, o manifesto, o registro do menu, as opções de instalação e o próprio instalador, usado pelo item *Desinstalar...*.
  - A remoção só apaga a pasta se o manifesto for desta extensão.
  - Uma pasta inválida passada em `/ide:` é recusada, sem cair na detecção automática.
  - O item *Desinstalar...* do menu executa o instalador guardado dentro da pasta do SSMS, que só administradores podem alterar.
- **Sem rede além do seu SQL Server:** sem telemetria, sem atualização automática, sem downloads.
- **Log local** mínimo em `%LOCALAPPDATA%\SqlTextComplete\log.txt` (máx. ~1 MB). Mensagens de erro do servidor podem conter o nome do login.
- Para desligar o acesso ao banco e ficar só com palavras‑chave e snippets: `"loadDatabaseMetadata": false`.

## Desempenho

- Na thread de UI só roda uma checagem barata, limitada ao lote atual (desde o último `GO`). A análise do script e a busca de metadados rodam em segundo plano.
- Os metadados são carregados **uma vez por banco**, numa única ida ao servidor, e ficam em cache. Ao expirar, a versão anterior continua sendo usada enquanto a nova carrega. Colunas de objetos de sistema (`sys.*`) só são buscadas quando usadas.
- A lista é limitada e a filtragem é feita em memória a cada tecla.

## Como funciona

```
src/SqlTextComplete.Core   motor independente do SSMS (netstandard2.0, testável):
                           tokenizador, análise de lotes/instruções/aliases, motor de completação,
                           snippets, formatador, expansão de *
src/SqlTextComplete.Ssms   integração MEF com o editor do SSMS 22 (net472): fonte de completação,
                           filtro/seleção, commit, comandos de teclado/formatação, leitura de metadados
tests/                     testes do núcleo (xUnit)
```

O núcleo é compilado dentro da mesma DLL. As DLLs do SSMS/Visual Studio são referenciadas da instalação local e **não** são redistribuídas. A conexão da janela ativa é obtida por reflexão sobre APIs internas do SSMS. Se uma versão futura do SSMS mudá‑las, a extensão continua funcionando só com palavras‑chave e snippets, e registra o motivo no log.

## Limitações conhecidas

- A análise é heurística e tolerante a erros, não um parser completo. Construções muito incomuns podem não ter contexto perfeito.
- O formatador é propositalmente enxuto: `CASE` fica em linha e não há quebra automática por largura.
- Se o próprio SSMS tratar `Formatar Documento` para arquivos SQL, use *Formatar Seleção* ou desative o formatador do SSMS.
