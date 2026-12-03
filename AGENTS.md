# AGENTS.md

Guia de referência para agentes de desenvolvimento que atuam neste repositório.

> **Nota de manutenção:** consulte os arquivos de projeto (`MdToOffice.csproj`, `MdToOffice.slnx`) e de configuração (`Config/ConfigFile.json`) para detalhes mutáveis como versão do projeto, target framework ou lista atual de perfis/estilos.

## Visão Geral

**MdToOffice** é uma aplicação console em C# para Windows que converte conteúdo Markdown em dois formatos voltados ao Microsoft Office:

1. **HTML formatado no Clipboard do Windows (`CF_HTML`)** — pronto para colagem direta no Word/OneNote com estilos CSS embutidos.
2. **Arquivo `.docx` nativo (WordprocessingML / OOXML)** — gerado diretamente do Markdown sem passar por HTML.

O projeto não utiliza pacotes NuGet externos: toda a implementação depende exclusivamente da BCL do .NET (incluindo Windows Forms apenas para acesso ao Clipboard e `System.IO.Compression` para empacotamento `.docx`).

## Estrutura do Repositório

- `MdToOffice.slnx` — solução principal (formato XML).
- `MdToOffice/MdToOffice.csproj` — definição do projeto, assets copiados para o output e target de build.
- `MdToOffice/Program.cs` — ponto de entrada, leitura de argumentos/perfis, orquestração dos pipelines HTML e DOCX e gravação no Clipboard.
- `MdToOffice/MarkDown.cs` — parser de Markdown para HTML e tipos internos de leitura/reconhecimento de blocos e tabelas.
- `MdToOffice/DocxWriter.cs` — gerador de `.docx` (OOXML) diretamente a partir do Markdown.
- `MdToOffice/Models/ConfigFile.cs` — modelos de desserialização de `Config/ConfigFile.json`.
- `MdToOffice/Config/ConfigFile.json` — regras de pós-processamento HTML (`RemoveTag`) organizadas por perfil.
- `MdToOffice/Style/` — folhas de estilo CSS incorporadas ao HTML gerado conforme o perfil ativo.
- `MdToOffice/Mock/` — arquivos Markdown de apoio para testes manuais locais.
- `MdToOffice/Temp/index.html` — último HTML gerado, salvo para depuração.

## Build e Execução

```powershell
# Compilar
dotnet build MdToOffice/MdToOffice.csproj

# Executar com estilo padrão
dotnet run --project MdToOffice/MdToOffice.csproj

# Executar com um perfil específico (ex.: argumento correspondente ao switch em Program.cs)
dotnet run --project MdToOffice/MdToOffice.csproj -- <PERFIL>
```

- Não há projeto de testes automatizados, linter ou formatador configurado no repositório.
- O ambiente de execução requer Windows devido ao uso da API de Clipboard do Windows Forms.

## Arquitetura e Fluxo de Dados

### 1. Pipeline HTML → Clipboard
1. **Entrada**: obtém o texto Markdown em `Program.cs`.
2. **Conversão**: `MarkDown.ConverterParaHtml()` transforma blocos (código cercado, cabeçalhos, regras horizontais, citações, tabelas, listas e parágrafos) e marcações inline em fragmentos HTML.
3. **Empacotamento**: `Program.cs` envolve o fragmento em um documento HTML completo com o CSS do perfil selecionado em `Style/`.
4. **Pós-processamento**: `SubstituirTagsHtml()` aplica em sequência as substituições definidas nos perfis carregados de `Config/ConfigFile.json`.
5. **Saída**: `CopiarHtmlParaClipboard()` grava no Clipboard tanto o payload `CF_HTML` quanto uma alternativa em texto puro, e salva o resultado em `Temp/index.html`.

### 2. Pipeline Markdown → `.docx` nativo
- `DocxWriter.Salvar()` analisa o Markdown diretamente e monta os XMLs OOXML (`[Content_Types].xml`, `_rels/.rels`, `word/document.xml`, `word/styles.xml`, `word/numbering.xml`, `word/_rels/document.xml.rels`) em um arquivo `.docx` via `ZipArchive`, salvo na pasta `Downloads` do usuário.

### Como adicionar um novo perfil de estilo
1. Criar o arquivo `.css` em `MdToOffice/Style/` e incluí-lo com `CopyToOutputDirectory` em `MdToOffice.csproj`.
2. Adicionar o perfil correspondente em `MdToOffice/Config/ConfigFile.json`.
3. Mapear o argumento no `switch` de `MdToOffice/Program.cs`.

## Detalhes Críticos e Armadilhas

- **Auto-incremento de versão no build**: `MdToOffice.csproj` possui o target MSBuild `IncrementPatchVersion` (`AfterTargets="Build"`), que incrementa `<Version>` no próprio `.csproj` após cada build bem-sucedido (`Debug` ou `Release`). Fique atento a alterações automáticas no `.csproj` ao revisar diffs ou preparar commits.
- **`[STAThread]` obrigatório no `Main`**: a API `Clipboard` do Windows Forms exige apartamento COM STA; remover o atributo quebra a cópia silenciosamente.
- **Acoplamento interno entre `MarkDown.cs` e `DocxWriter.cs`**: `DocxWriter` reutiliza tipos `internal` definidos em `MarkDown.cs` (`CursorDeLinhas`, `PadroesMarkdown`, `LinhaDeTabela`, `AlinhamentosDeColuna`). Alterações nesses tipos impactam ambos os pipelines.
- **Perfis de `Config/ConfigFile.json` são aditivos**: o perfil `"all"` é sempre carregado primeiro; perfis adicionais passados via CLI são anexados e aplicados na ordem após `"all"`.
- **Origem da entrada em `Program.cs`**: durante desenvolvimento local, a leitura pode alternar entre `Clipboard.GetText` e arquivos em `Mock/`. Verifique `Program.cs` antes de assumir qual origem está ativa.
- **Assets de runtime por caminho relativo**: `Config/`, `Style/`, `Mock/` e `Temp/index.html` são resolvidos por caminho relativo ao diretório de trabalho e dependem de `CopyToOutputDirectory` no `.csproj`.
- **Cabeçalho `CF_HTML`**: `CriarClipboardHtml()` calcula os offsets de `StartHTML`/`EndHTML`/`StartFragment`/`EndFragment` manualmente usando `string.Length` (unidades UTF-16), enquanto a especificação `CF_HTML` trabalha com offsets de bytes UTF-8. Caracteres multibyte (acentuação, emojis) exigem cuidado caso esse cálculo seja ajustado.
- **Ordem dos conversores de bloco**: em `ConversoresDeBloco`, a ordem de avaliação é significativa e `ConversorDeParagrafo` deve permanecer por último por atuar como fallback para qualquer linha.
- **Proteção de trechos inline**: `TextoInline` substitui trechos já convertidos (código inline, imagens, links) por marcadores na área de uso privado Unicode (`\uE000...\uE001`) via `TrechosProtegidos` antes do escape HTML e das regexes de ênfase.
- **Classes CSS de tabela**: `ConversorDeTabela` alterna as classes `inpar` (grafia usada intencionalmente) e `par` nas células `<td>`; alterar esse nome quebra a estilização zebrada nos arquivos CSS.
- **`Temp/index.html` é sobrescrito a cada execução**: útil para inspecionar o HTML final antes de depurar problemas de colagem no Word.

## Convenções de Código

- **Idioma dos identificadores**:
  - `MarkDown.cs` e `DocxWriter.cs` usam **português brasileiro** nos nomes de tipos, métodos e variáveis (`CursorDeLinhas`, `ConversorDeCabecalho`, `SegmentoInline`, etc.).
  - `Models/ConfigFile.cs` usa **inglês**; em `Program.cs`, mantenha consistência com os padrões já adotados no arquivo.
- **Recursos de projeto**: `Nullable` e `ImplicitUsings` estão habilitados globalmente — use anotações de nulabilidade (`?`) e verificações adequadas.
- **Visibilidade de helpers**: prefira `internal sealed` para classes auxiliares de instância e `internal static` para utilitários sem estado.
- **Expressões regulares**: declare padrões como campos `static readonly` em classes dedicadas (como `PadroesMarkdown` e `PadroesInline`) ou campos estáticos da classe, evitando instanciar `Regex` inline dentro de loops.
- **Sem dependências externas**: priorize APIs nativas da BCL antes de propor novos pacotes NuGet.
