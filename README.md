# SQL Text Complete

Extensão leve para o **SQL Server Management Studio 22** (SQL Server 2025 e anteriores) que completa o T‑SQL enquanto você digita, com snippets, expansão de `SELECT *`, maiúsculas automáticas de palavras‑chave e formatação.

Uma única DLL (~185 KB), sem dependências de terceiros, sem telemetria.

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

**Confirmação:** `Tab`/`Enter` confirmam. Os caracteres `.` `,` `(` `)` `;` `=` também confirmam, mas só quando faz sentido para o tipo do item. Por exemplo, `.` confirma uma tabela ou um alias, nunca uma palavra‑chave. Em posições onde você provavelmente digita um nome novo (alias, nome de coluna), nada fica pré‑selecionado com força.

**Snippets:** digite o atalho e confirme. Alguns exemplos:

`ssf` → `SELECT * FROM` · `sst` → `SELECT TOP 100 * FROM` · `scf` → `SELECT COUNT(*) FROM` · `ii` → `INSERT INTO ... VALUES` · `upd` · `del` · `ij`/`lj` (JOINs) · `btc` (TRY/CATCH) · `tran` (transação com TRY/CATCH) · `ife`/`ifne` · `cte` · `cas` · `rn` (ROW_NUMBER) · `crp`/`crv`/`crf`/`crt` (CREATE OR ALTER ...) · `tt` (#temp) · `cur` (cursor) · `dti` (DROP TABLE IF EXISTS).

Você pode criar os seus no `settings.json`.

**Edição**

- **`SELECT *` + `Tab`** troca o `*` (ou `alias.*`) pela lista de colunas.
- **Palavras‑chave em maiúsculas enquanto digita** (`select` → `SELECT` ao digitar espaço, Enter, `(`, `,`...). Nunca mexe em strings, comentários, `[colchetes]` ou `alias.coluna`.
- **Formatar documento** (`Ctrl+K, Ctrl+D`) e **formatar seleção** (`Ctrl+K, Ctrl+F`). Quebra as cláusulas, põe uma coluna por linha, coloca `AND`/`OR` em linha nova, indenta subconsultas e `BEGIN/END`, padroniza a caixa e os espaços. **Garantia:** antes de aplicar, a extensão confere que o resultado tem exatamente os mesmos tokens do original (só espaços e a caixa das palavras‑chave mudam). Se algo diferente fosse alterado, a formatação é cancelada. Um único `Ctrl+Z` desfaz tudo.

## Requisitos

- SSMS 22 (x64). O SSMS 21 e anteriores não são suportados (usam outra versão do editor).
- Para compilar: .NET SDK 8 ou superior. Não precisa de Visual Studio.

## Compilar e instalar

```powershell
.\build.ps1
```

Gera `artifacts\SqlTextComplete\` e `artifacts\SqlTextComplete.vsix`. Com o SSMS **fechado**, em um PowerShell **como Administrador**:

```powershell
.\install.ps1
```

Para remover:

```powershell
.\uninstall.ps1
```

Se o SSMS estiver em outro lugar, use `-SsmsIdeDir "...\Release\Common7\IDE"` nos três scripts.

> **Dica:** desative o IntelliSense nativo para não ver duas listas: *Ferramentas > Opções > Editor de Texto > Transact‑SQL > IntelliSense > Habilitar IntelliSense*. Se usar outra extensão de completação de SQL, desative‑a também.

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
