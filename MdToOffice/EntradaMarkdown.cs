using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Linq;

public enum TipoConteudoEntrada
{
    Desconhecido,
    Vazio,
    Markdown,
    Html,
    Xml,
    Json,
    Css,
    Rtf,
    CodigoFonte,
    Url,
    TextoSimples,
    Binario
}

public enum OrigemEntrada
{
    Nenhuma,
    ArgumentoArquivo,
    ClipboardArquivoDrop,
    ClipboardCaminhoArquivo,
    ClipboardTexto
}

public sealed record ResultadoEntrada(
    bool Valido,
    OrigemEntrada Origem,
    TipoConteudoEntrada TipoConteudo,
    string? CaminhoArquivo,
    string? ConteudoMarkdown,
    string Mensagem);

internal static class ResolvedorDeEntrada
{
    private const long TamanhoMaximoArquivoBytes = 20 * 1024 * 1024; // 20 MB

    public static ResultadoEntrada ObterEValidar(string? caminhoPorArgumento)
    {
        if (!string.IsNullOrWhiteSpace(caminhoPorArgumento))
        {
            var caminhoNormalizado = ValidadorDeCaminhoArquivo.NormalizarCandidato(caminhoPorArgumento);
            return ProcessarArquivo(caminhoNormalizado, OrigemEntrada.ArgumentoArquivo);
        }

        if (Clipboard.ContainsFileDropList())
        {
            var arquivos = Clipboard.GetFileDropList();
            if (arquivos.Count == 1 && !string.IsNullOrWhiteSpace(arquivos[0]))
            {
                return ProcessarArquivo(arquivos[0]!, OrigemEntrada.ClipboardArquivoDrop);
            }

            if (arquivos.Count > 1)
            {
                return new ResultadoEntrada(
                    Valido: false,
                    Origem: OrigemEntrada.ClipboardArquivoDrop,
                    TipoConteudo: TipoConteudoEntrada.Desconhecido,
                    CaminhoArquivo: null,
                    ConteudoMarkdown: null,
                    Mensagem: $"A área de transferência contém {arquivos.Count} arquivos. Selecione apenas um arquivo Markdown por vez.");
            }
        }

        var textoClipboard = LerTextoDoClipboard();
        if (string.IsNullOrWhiteSpace(textoClipboard))
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: OrigemEntrada.Nenhuma,
                TipoConteudo: TipoConteudoEntrada.Vazio,
                CaminhoArquivo: null,
                ConteudoMarkdown: null,
                Mensagem: "A área de transferência está vazia ou não contém texto nem endereço de arquivo.");
        }

        return ProcessarTextoOuCaminho(textoClipboard, OrigemEntrada.ClipboardTexto, OrigemEntrada.ClipboardCaminhoArquivo);
    }

    public static ResultadoEntrada ProcessarTextoOuCaminho(
        string entradaBruta,
        OrigemEntrada origemTexto = OrigemEntrada.ClipboardTexto,
        OrigemEntrada origemCaminho = OrigemEntrada.ClipboardCaminhoArquivo)
    {
        if (string.IsNullOrWhiteSpace(entradaBruta))
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: origemTexto,
                TipoConteudo: TipoConteudoEntrada.Vazio,
                CaminhoArquivo: null,
                ConteudoMarkdown: null,
                Mensagem: "O conteúdo de entrada está vazio.");
        }

        if (ValidadorDeCaminhoArquivo.TentarInterpretarComoEndereco(entradaBruta, out var caminhoCandidato))
        {
            return ProcessarArquivo(caminhoCandidato, origemCaminho);
        }

        return ValidarConteudoTextual(entradaBruta, origemTexto, caminhoArquivo: null);
    }

    public static ResultadoEntrada ProcessarArquivo(string caminhoBruto, OrigemEntrada origem)
    {
        if (!ValidadorDeCaminhoArquivo.ValidarEndereco(caminhoBruto, out var caminhoCompleto, out var erroEndereco))
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: origem,
                TipoConteudo: TipoConteudoEntrada.Desconhecido,
                CaminhoArquivo: caminhoBruto,
                ConteudoMarkdown: null,
                Mensagem: erroEndereco);
        }

        if (Directory.Exists(caminhoCompleto))
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: origem,
                TipoConteudo: TipoConteudoEntrada.Desconhecido,
                CaminhoArquivo: caminhoCompleto,
                ConteudoMarkdown: null,
                Mensagem: $"O endereço informado aponta para um diretório, e não para um arquivo: '{caminhoCompleto}'.");
        }

        if (!File.Exists(caminhoCompleto))
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: origem,
                TipoConteudo: TipoConteudoEntrada.Desconhecido,
                CaminhoArquivo: caminhoCompleto,
                ConteudoMarkdown: null,
                Mensagem: $"Arquivo não encontrado no endereço informado: '{caminhoCompleto}'.");
        }

        byte[] bytes;
        try
        {
            var info = new FileInfo(caminhoCompleto);
            if (info.Length == 0)
            {
                return new ResultadoEntrada(
                    Valido: false,
                    Origem: origem,
                    TipoConteudo: TipoConteudoEntrada.Vazio,
                    CaminhoArquivo: caminhoCompleto,
                    ConteudoMarkdown: null,
                    Mensagem: $"O arquivo está vazio: '{caminhoCompleto}'.");
            }

            if (info.Length > TamanhoMaximoArquivoBytes)
            {
                return new ResultadoEntrada(
                    Valido: false,
                    Origem: origem,
                    TipoConteudo: TipoConteudoEntrada.Desconhecido,
                    CaminhoArquivo: caminhoCompleto,
                    ConteudoMarkdown: null,
                    Mensagem: $"O arquivo excede o limite máximo suportado ({TamanhoMaximoArquivoBytes / (1024 * 1024)} MB): '{caminhoCompleto}'.");
            }

            bytes = File.ReadAllBytes(caminhoCompleto);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: origem,
                TipoConteudo: TipoConteudoEntrada.Desconhecido,
                CaminhoArquivo: caminhoCompleto,
                ConteudoMarkdown: null,
                Mensagem: $"Não foi possível ler o arquivo '{caminhoCompleto}': {ex.Message}");
        }

        if (DetectorDeArquivoBinario.EhBinario(bytes))
        {
            return new ResultadoEntrada(
                Valido: false,
                Origem: origem,
                TipoConteudo: TipoConteudoEntrada.Binario,
                CaminhoArquivo: caminhoCompleto,
                ConteudoMarkdown: null,
                Mensagem: $"O arquivo '{caminhoCompleto}' contém dados binários e não é um documento Markdown válido.");
        }

        var textoArquivo = DecodificadorDeTexto.Decodificar(bytes);
        return ValidarConteudoTextual(textoArquivo, origem, caminhoCompleto);
    }

    public static ResultadoEntrada ValidarConteudoTextual(
        string conteudo,
        OrigemEntrada origem,
        string? caminhoArquivo)
    {
        var analise = ValidadorDeConteudoMarkdown.Analisar(conteudo);
        if (analise.EhMarkdownValido)
        {
            return new ResultadoEntrada(
                Valido: true,
                Origem: origem,
                TipoConteudo: TipoConteudoEntrada.Markdown,
                CaminhoArquivo: caminhoArquivo,
                ConteudoMarkdown: conteudo,
                Mensagem: analise.Mensagem);
        }

        var prefixoOrigem = caminhoArquivo is null
            ? "Conteúdo inválido para conversão."
            : $"O conteúdo do arquivo '{caminhoArquivo}' não é um Markdown válido.";

        return new ResultadoEntrada(
            Valido: false,
            Origem: origem,
            TipoConteudo: analise.TipoDetectado,
            CaminhoArquivo: caminhoArquivo,
            ConteudoMarkdown: null,
            Mensagem: $"{prefixoOrigem} Tipo detectado: {DescricaoTipo(analise.TipoDetectado)}. {analise.Mensagem}");
    }

    private static string LerTextoDoClipboard()
    {
        if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
        {
            return Clipboard.GetText(TextDataFormat.UnicodeText);
        }

        if (Clipboard.ContainsText(TextDataFormat.Text))
        {
            return Clipboard.GetText(TextDataFormat.Text);
        }

        return string.Empty;
    }

    public static string DescricaoTipo(TipoConteudoEntrada tipo) => tipo switch
    {
        TipoConteudoEntrada.Vazio => "Vazio",
        TipoConteudoEntrada.Markdown => "Markdown",
        TipoConteudoEntrada.Html => "HTML",
        TipoConteudoEntrada.Xml => "XML",
        TipoConteudoEntrada.Json => "JSON",
        TipoConteudoEntrada.Css => "CSS",
        TipoConteudoEntrada.Rtf => "RTF",
        TipoConteudoEntrada.CodigoFonte => "Código-fonte",
        TipoConteudoEntrada.Url => "URL",
        TipoConteudoEntrada.TextoSimples => "Texto simples (sem marcação Markdown)",
        TipoConteudoEntrada.Binario => "Arquivo binário",
        _ => "Desconhecido"
    };
}

internal static class ValidadorDeCaminhoArquivo
{
    private const int TamanhoMaximoCandidato = 1024;

    private static readonly Regex PadraoDriveWindows =
        new(@"^[A-Za-z]:[\\/]", RegexOptions.CultureInvariant);

    private static readonly Regex PadraoUnc =
        new(@"^\\\\[^\\/\s]+\\[^\\/\s]+", RegexOptions.CultureInvariant);

    private static readonly Regex PadraoRelativoExplicito =
        new(@"^\.\.?[\\/]", RegexOptions.CultureInvariant);

    private static readonly Regex PadraoUriArquivo =
        new(@"^file://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoUrlWeb =
        new(@"^(https?|ftp|mailto):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoCaminhoRelativoComBarraInvertida =
        new(@"^[A-Za-z0-9_.\-][^\\/\r\n<>""|?*{}]*(\\[A-Za-z0-9_.\-][^\\/\r\n<>""|?*{}]*)+$", RegexOptions.CultureInvariant);

    private static readonly char[] CaracteresInvalidosDeCaminho = Path.GetInvalidPathChars();
    private static readonly char[] CaracteresInvalidosDeNome = Path.GetInvalidFileNameChars();

    public static string NormalizarCandidato(string textoBruto)
    {
        var aparado = textoBruto.Trim();

        if (aparado.Length >= 2)
        {
            var envoltoAspasDuplas = aparado.StartsWith('"') && aparado.EndsWith('"');
            var envoltoAspasSimples = aparado.StartsWith('\'') && aparado.EndsWith('\'');
            if (envoltoAspasDuplas || envoltoAspasSimples)
            {
                aparado = aparado[1..^1].Trim();
            }
        }

        if (PadraoUriArquivo.IsMatch(aparado) &&
            Uri.TryCreate(aparado, UriKind.Absolute, out var uri) &&
            uri.IsFile)
        {
            return uri.LocalPath;
        }

        return aparado;
    }

    public static bool TentarInterpretarComoEndereco(string entradaBruta, out string caminho)
    {
        caminho = string.Empty;

        var aparado = entradaBruta.Trim();
        if (aparado.Length == 0 || aparado.Length > TamanhoMaximoCandidato)
            return false;

        if (aparado.Contains('\n') || aparado.Contains('\r'))
            return false;

        var candidato = NormalizarCandidato(aparado);
        if (candidato.Length == 0)
            return false;

        if (PadraoUrlWeb.IsMatch(candidato))
            return false;

        if (PadraoDriveWindows.IsMatch(candidato) ||
            PadraoUnc.IsMatch(candidato) ||
            PadraoRelativoExplicito.IsMatch(candidato) ||
            PadraoUriArquivo.IsMatch(aparado))
        {
            caminho = candidato;
            return true;
        }

        if (PadraoCaminhoRelativoComBarraInvertida.IsMatch(candidato) && !ContemSintaxeMarkdownEmLinhaUnica(candidato))
        {
            caminho = candidato;
            return true;
        }

        // Caso seja um caminho relativo simples (ex.: "AGENTS.md" ou "Mock/fiapMarkDownExample1.md"),
        // só interpreta como endereço se for sintaticamente válido e existir no disco.
        if (ValidarEndereco(candidato, out var caminhoCompleto, out _) &&
            (File.Exists(caminhoCompleto) || Directory.Exists(caminhoCompleto)))
        {
            caminho = candidato;
            return true;
        }

        return false;
    }

    public static bool ValidarEndereco(string caminho, out string caminhoCompleto, out string erro)
    {
        caminhoCompleto = string.Empty;
        erro = string.Empty;

        if (string.IsNullOrWhiteSpace(caminho))
        {
            erro = "O endereço do arquivo está vazio.";
            return false;
        }

        if (caminho.IndexOfAny(CaracteresInvalidosDeCaminho) >= 0)
        {
            erro = $"O endereço do arquivo contém caracteres inválidos: '{caminho}'.";
            return false;
        }

        var restante = caminho;
        if (PadraoDriveWindows.IsMatch(restante))
        {
            restante = restante[3..];
        }
        else if (restante.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var partesUnc = restante[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (partesUnc.Length < 2)
            {
                erro = $"O endereço UNC informado está incompleto ou inválido: '{caminho}'.";
                return false;
            }

            restante = string.Join('\\', partesUnc.Skip(2));
        }

        var segmentos = restante.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var segmento in segmentos)
        {
            if (segmento.IndexOfAny(CaracteresInvalidosDeNome) >= 0)
            {
                erro = $"O endereço do arquivo contém caracteres inválidos no segmento '{segmento}': '{caminho}'.";
                return false;
            }
        }

        try
        {
            caminhoCompleto = Path.GetFullPath(caminho);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            erro = $"O endereço do arquivo é inválido ('{caminho}'): {ex.Message}";
            return false;
        }
    }

    private static bool ContemSintaxeMarkdownEmLinhaUnica(string linha)
    {
        return PadroesMarkdown.IniciaBlocoEspecial(linha)
            || PadroesInline.CodigoInline.IsMatch(linha)
            || PadroesInline.Imagem.IsMatch(linha)
            || PadroesInline.Link.IsMatch(linha)
            || PadroesInline.NegritoItalico.IsMatch(linha)
            || PadroesInline.Negrito.IsMatch(linha);
    }
}

internal static class DetectorDeArquivoBinario
{
    private static readonly byte[][] AssinaturasBinarias =
    {
        "%PDF-"u8.ToArray(),
        new byte[] { 0x50, 0x4B, 0x03, 0x04 }, // ZIP / DOCX / XLSX / PPTX
        new byte[] { 0x50, 0x4B, 0x05, 0x06 }, // ZIP vazio
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, // PNG
        new byte[] { 0xFF, 0xD8, 0xFF }, // JPEG
        "GIF87a"u8.ToArray(),
        "GIF89a"u8.ToArray(),
        new byte[] { 0x1F, 0x8B }, // GZIP
        new byte[] { 0x7F, 0x45, 0x4C, 0x46 }, // ELF
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }, // OLE2 (.doc/.xls/.ppt)
        new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }, // 7z
        new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07 }, // RAR
        new byte[] { 0x00, 0x01, 0x00, 0x00 }, // TTF
        new byte[] { 0x4F, 0x54, 0x54, 0x4F }, // OTF
    };

    public static bool EhBinario(byte[] bytes)
    {
        if (bytes.Length == 0)
            return false;

        if (TemBomUnicodeMultibyte(bytes))
            return false;

        foreach (var assinatura in AssinaturasBinarias)
        {
            if (ComecaCom(bytes, assinatura))
                return true;
        }

        // Executável Windows (PE/MZ) com presença de bytes nulos
        if (bytes.Length >= 2 && bytes[0] == 0x4D && bytes[1] == 0x5A && bytes.Take(Math.Min(bytes.Length, 4096)).Contains((byte)0))
            return true;

        var amostra = Math.Min(bytes.Length, 8192);
        var controles = 0;

        for (var i = 0; i < amostra; i++)
        {
            var b = bytes[i];
            if (b == 0x00)
                return true;

            if (b < 0x20 && b != 0x09 && b != 0x0A && b != 0x0D && b != 0x0C)
                controles++;
        }

        return (double)controles / amostra > 0.02;
    }

    private static bool TemBomUnicodeMultibyte(byte[] bytes)
    {
        if (bytes.Length >= 4)
        {
            // UTF-32 LE / BE
            if ((bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00) ||
                (bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF))
                return true;
        }

        if (bytes.Length >= 2)
        {
            // UTF-16 LE / BE
            if ((bytes[0] == 0xFF && bytes[1] == 0xFE) ||
                (bytes[0] == 0xFE && bytes[1] == 0xFF))
                return true;
        }

        return false;
    }

    private static bool ComecaCom(byte[] bytes, byte[] prefixo)
    {
        if (bytes.Length < prefixo.Length)
            return false;

        for (var i = 0; i < prefixo.Length; i++)
        {
            if (bytes[i] != prefixo[i])
                return false;
        }

        return true;
    }
}

internal static class DecodificadorDeTexto
{
    private static readonly UTF8Encoding Utf8Estrito =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string Decodificar(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            return Encoding.UTF32.GetString(bytes, 4, bytes.Length - 4);

        if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            return new UTF32Encoding(bigEndian: true, byteOrderMark: false).GetString(bytes, 4, bytes.Length - 4);

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            return Utf8Estrito.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}

internal sealed record AnaliseConteudo(
    bool EhMarkdownValido,
    TipoConteudoEntrada TipoDetectado,
    string Mensagem);

internal static class ValidadorDeConteudoMarkdown
{
    private static readonly Regex PadraoUrlIsolada =
        new(@"^(https?|ftp|mailto):\/\/?\S+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoCabecalhoCfHtml =
        new(@"^Version:\s*\d+(\.\d+)?\r?\nStartHTML:\s*\d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoInicioHtml =
        new(@"^\s*(<!DOCTYPE\s+html\b|<html\b|<head\b|<body\b|<!--\s*StartFragment\s*-->)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoInicioXml =
        new(@"^\s*<\?xml\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoTagHtmlConhecida =
        new(@"<\s*/?\s*(html|head|body|title|meta|link|style|script|div|span|p|h[1-6]|table|thead|tbody|tfoot|tr|td|th|ul|ol|li|section|article|header|footer|nav|main|aside|form|input|button|select|option|textarea|label|blockquote|pre|code|a|img|strong|em|b|i|u|br|hr|iframe|canvas|svg)\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoParTagHtml =
        new(@"<\s*(html|head|body|title|style|script|div|span|p|h[1-6]|table|thead|tbody|tfoot|tr|td|th|ul|ol|li|section|article|header|footer|nav|main|aside|form|button|select|textarea|label|blockquote|pre|code|a|strong|em|b|i|u)\b[^>]*>.*?</\s*\1\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoTagHtmlBloco =
        new(@"<\s*(html|head|body|style|script|div|p|h[1-6]|table|thead|tbody|tr|td|th|ul|ol|li|section|article|header|footer|nav|main|form|blockquote|pre)\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoComentarioCss =
        new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex PadraoRegraCss =
        new(@"(?:^|[\r\n}])\s*(?:@[a-z-]+[^{]*|[a-zA-Z0-9_.*#:\[\]\(\)\s,>~+=-]+)\s*\{\s*(?:[a-zA-Z-]+\s*:\s*[^;{}]+;\s*)+\}",
            RegexOptions.CultureInvariant);

    private static readonly Regex PadraoLinhaCodigoForte =
        new(@"^\s*(?:using\s+[\w.]+;|namespace\s+[\w.]+|import\s+.+|from\s+[\w.]+\s+import\s+|#include\s+[<""]|package\s+[\w.]+;|(?:public|private|protected|internal)\s+(?:static\s+|sealed\s+|abstract\s+|readonly\s+|async\s+)*(?:class|interface|record|struct|enum|void|int|string|bool|Task|var)\b|function\s+\w+\s*\(|def\s+\w+\s*\(|class\s+\w+\s*[:{]|(?:const|let|var)\s+\w+\s*=\s*.+;|SELECT\s+.+\s+FROM\s+|CREATE\s+TABLE\s+|INSERT\s+INTO\s+)",
            RegexOptions.CultureInvariant);

    private static readonly HashSet<string> TagsRaizHtml = new(StringComparer.OrdinalIgnoreCase)
    {
        "html", "head", "body", "div", "span", "p", "h1", "h2", "h3", "h4", "h5", "h6",
        "table", "thead", "tbody", "tr", "td", "th", "ul", "ol", "li", "section", "article",
        "header", "footer", "nav", "main", "form", "style", "script", "blockquote", "pre",
        "code", "a", "img", "strong", "em", "b", "i", "br", "hr"
    };

    public static AnaliseConteudo Analisar(string? conteudo)
    {
        if (string.IsNullOrWhiteSpace(conteudo))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Vazio, "O conteúdo está vazio.");
        }

        if (ContemCaracteresBinariosOuControle(conteudo))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Binario, "O conteúdo contém caracteres binários ou de controle não suportados.");
        }

        var aparado = conteudo.Trim();

        if (!aparado.Contains('\n') && !aparado.Contains('\r') && PadraoUrlIsolada.IsMatch(aparado))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Url, "Uma URL isolada não é um documento Markdown válido.");
        }

        if (aparado.StartsWith(@"{\rtf", StringComparison.OrdinalIgnoreCase))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Rtf, "Conteúdo RTF não é suportado; forneça Markdown.");
        }

        if (EhJsonValido(aparado))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Json, "Conteúdo JSON não é suportado; forneça Markdown.");
        }

        if (PadraoCabecalhoCfHtml.IsMatch(aparado) || PadraoInicioHtml.IsMatch(aparado))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Html, "O conteúdo já está em formato HTML; forneça Markdown.");
        }

        if (PadraoInicioXml.IsMatch(aparado))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Xml, "Conteúdo XML não é suportado; forneça Markdown.");
        }

        var estatisticas = AnalisarEstruturaMarkdown(conteudo);

        var textoForaDeCodigo = PadroesInline.CodigoInline.Replace(estatisticas.TextoForaDeCercas, " ");

        if (EhFragmentoHtmlEnvolvente(textoForaDeCodigo, estatisticas))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Html, "O conteúdo parece ser HTML em vez de Markdown.");
        }

        if (EhXmlSemCabecalho(aparado))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Xml, "Conteúdo XML não é suportado; forneça Markdown.");
        }

        if (estatisticas.BlocosDeCodigoFechados == 0 && EhCssPredominante(textoForaDeCodigo, estatisticas))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Css, "Conteúdo CSS não é suportado; forneça Markdown.");
        }

        if (estatisticas.BlocosDeCodigoFechados == 0 && EhCodigoFontePredominante(textoForaDeCodigo, estatisticas))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.CodigoFonte, "O conteúdo parece ser código-fonte em vez de Markdown.");
        }

        if (EhHtmlPredominante(aparado, textoForaDeCodigo, estatisticas))
        {
            return new AnaliseConteudo(false, TipoConteudoEntrada.Html, "O conteúdo parece ser HTML em vez de Markdown.");
        }

        if (estatisticas.TemCercaAbertaSemFechamento)
        {
            return new AnaliseConteudo(
                false,
                TipoConteudoEntrada.Desconhecido,
                "O Markdown possui um bloco de código cercado (```) aberto sem fechamento correspondente.");
        }

        if (estatisticas.TotalElementosMarkdown > 0)
        {
            return new AnaliseConteudo(
                true,
                TipoConteudoEntrada.Markdown,
                $"Markdown válido ({estatisticas.ResumoElementos()}).");
        }

        return new AnaliseConteudo(
            false,
            TipoConteudoEntrada.TextoSimples,
            "Nenhum elemento de marcação Markdown foi encontrado (cabeçalhos, listas, tabelas, citações, blocos de código, links, imagens ou ênfase).");
    }

    private static bool ContemCaracteresBinariosOuControle(string texto)
    {
        var amostra = Math.Min(texto.Length, 8192);
        var controles = 0;

        for (var i = 0; i < amostra; i++)
        {
            var c = texto[i];
            if (c == '\0')
                return true;

            if (char.IsControl(c) && c != '\r' && c != '\n' && c != '\t' && c != '\f')
                controles++;
        }

        return (double)controles / amostra > 0.02;
    }

    private static bool EhJsonValido(string aparado)
    {
        var pareceObjeto = aparado.StartsWith('{') && aparado.EndsWith('}');
        var pareceArray = aparado.StartsWith('[') && aparado.EndsWith(']');
        if (!pareceObjeto && !pareceArray)
            return false;

        try
        {
            using var _ = JsonDocument.Parse(aparado);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool EhXmlSemCabecalho(string aparado)
    {
        if (!aparado.StartsWith('<') || !aparado.EndsWith('>'))
            return false;

        try
        {
            var doc = XDocument.Parse(aparado);
            var nomeRaiz = doc.Root?.Name.LocalName;
            if (string.IsNullOrEmpty(nomeRaiz))
                return false;

            return !TagsRaizHtml.Contains(nomeRaiz);
        }
        catch
        {
            return false;
        }
    }

    private static bool EhFragmentoHtmlEnvolvente(string textoForaDeCodigo, EstatisticasMarkdown stats)
    {
        if (stats.BlocosDeCodigoFechados > 0)
            return false;

        var textoForaAparado = textoForaDeCodigo.Trim();
        if (!textoForaAparado.StartsWith('<') || !textoForaAparado.EndsWith('>'))
            return false;

        var paresHtml = PadraoParTagHtml.Matches(textoForaDeCodigo).Count;
        var tagsBloco = PadraoTagHtmlBloco.Matches(textoForaDeCodigo).Count;

        return paresHtml >= 1 || tagsBloco >= 1;
    }

    private static bool EhHtmlPredominante(string aparado, string textoForaDeCodigo, EstatisticasMarkdown stats)
    {
        var paresHtml = PadraoParTagHtml.Matches(textoForaDeCodigo).Count;
        var tagsBloco = PadraoTagHtmlBloco.Matches(textoForaDeCodigo).Count;
        var tagsConhecidas = PadraoTagHtmlConhecida.Matches(textoForaDeCodigo).Count;

        if (tagsConhecidas == 0)
            return false;

        // Documento com várias tags HTML estruturais dominando o conteúdo fora de cercas
        if (tagsBloco >= 2 && (paresHtml >= 2 || tagsConhecidas >= 4))
        {
            return tagsConhecidas >= stats.ElementosMarkdownFortes * 2 || stats.ElementosMarkdownFortes == 0;
        }

        if (paresHtml >= 1 && stats.TotalElementosMarkdown == 0)
        {
            return true;
        }

        // Começa com comentário HTML seguido de tags estruturais
        if (aparado.StartsWith("<!--", StringComparison.Ordinal) && tagsBloco >= 1 && stats.ElementosMarkdownFortes == 0)
        {
            return true;
        }

        return false;
    }

    private static bool EhCssPredominante(string textoForaDeCodigo, EstatisticasMarkdown stats)
    {
        if (stats.Cabecalhos > 0 || stats.Tabelas > 0 || stats.LinksOuImagens > 0 || stats.Citacoes > 0)
            return false;

        var semComentarios = PadraoComentarioCss.Replace(textoForaDeCodigo, string.Empty);
        var regras = PadraoRegraCss.Matches(semComentarios);
        if (regras.Count == 0)
            return false;

        var totalSemEspacos = semComentarios.Count(c => !char.IsWhiteSpace(c));
        if (totalSemEspacos == 0)
            return false;

        var caracteresRegrasSemEspacos = regras.Sum(m => m.Value.Count(c => !char.IsWhiteSpace(c)));
        var proporcao = (double)caracteresRegrasSemEspacos / totalSemEspacos;

        return (regras.Count >= 2 && proporcao >= 0.45)
            || (regras.Count == 1 && proporcao >= 0.70);
    }

    private static bool EhCodigoFontePredominante(string textoForaDeCodigo, EstatisticasMarkdown stats)
    {
        // Documentos Markdown com tabelas, links/imagens ou múltiplos cabeçalhos não são código-fonte puro
        if (stats.Tabelas > 0 || stats.LinksOuImagens > 0 || stats.Cabecalhos >= 2)
            return false;

        var linhas = textoForaDeCodigo.ReplaceLineEndings("\n").Split('\n');
        var linhasNaoVazias = 0;
        var linhasFortes = 0;
        var linhasSintaxeCodigo = 0;

        foreach (var linha in linhas)
        {
            var aparada = linha.Trim();
            if (aparada.Length == 0)
                continue;

            linhasNaoVazias++;

            if (PadraoLinhaCodigoForte.IsMatch(aparada))
                linhasFortes++;

            if (aparada.EndsWith(';') || aparada.EndsWith('{') || aparada == "}" || aparada == "};" || aparada.StartsWith("//", StringComparison.Ordinal))
                linhasSintaxeCodigo++;
        }

        if (linhasNaoVazias == 0)
            return false;

        var proporcaoSintaxe = (double)linhasSintaxeCodigo / linhasNaoVazias;

        if (linhasFortes >= 2 && (proporcaoSintaxe >= 0.25 || (stats.Enfases == 0 && stats.Citacoes == 0)))
            return true;

        return (linhasFortes >= 1 && proporcaoSintaxe >= 0.35 && stats.Cabecalhos == 0)
            || (linhasNaoVazias >= 4 && proporcaoSintaxe >= 0.60 && stats.Cabecalhos == 0 && stats.Citacoes == 0);
    }

    private static EstatisticasMarkdown AnalisarEstruturaMarkdown(string texto)
    {
        var linhas = texto.ReplaceLineEndings("\n").Split('\n');
        var foraDeCercas = new List<string>(linhas.Length);

        var dentroDeCerca = false;
        var blocosDeCodigoFechados = 0;
        var cabecalhos = 0;
        var tabelas = 0;
        var listas = 0;
        var citacoes = 0;
        var regrasHorizontais = 0;

        for (var i = 0; i < linhas.Length; i++)
        {
            var linha = linhas[i];

            if (dentroDeCerca)
            {
                if (PadroesMarkdown.FechamentoDeCerca.IsMatch(linha))
                {
                    dentroDeCerca = false;
                    blocosDeCodigoFechados++;
                }

                continue;
            }

            if (PadroesMarkdown.AberturaDeCerca.IsMatch(linha))
            {
                dentroDeCerca = true;
                continue;
            }

            foraDeCercas.Add(linha);

            if (string.IsNullOrWhiteSpace(linha))
                continue;

            if (PadroesMarkdown.Cabecalho.IsMatch(linha))
            {
                cabecalhos++;
                continue;
            }

            if (PadroesMarkdown.RegraHorizontal.IsMatch(linha))
            {
                regrasHorizontais++;
                continue;
            }

            if (PadroesMarkdown.Citacao.IsMatch(linha))
            {
                citacoes++;
                continue;
            }

            var proximaLinha = i + 1 < linhas.Length ? linhas[i + 1] : string.Empty;
            if (LinhaDeTabela.IniciaTabela(linha, proximaLinha))
            {
                tabelas++;
                i++; // Pula a linha delimitadora já validada
                continue;
            }

            if (PadroesMarkdown.ItemNaoOrdenado.IsMatch(linha) || PadroesMarkdown.ItemOrdenado.IsMatch(linha))
            {
                listas++;
            }
        }

        var textoForaDeCercas = string.Join("\n", foraDeCercas);
        var codigoInline = PadroesInline.CodigoInline.Matches(textoForaDeCercas).Count;
        var semCodigoInline = PadroesInline.CodigoInline.Replace(textoForaDeCercas, " ");

        var imagens = PadroesInline.Imagem.Matches(semCodigoInline).Count;
        var links = PadroesInline.Link.Matches(semCodigoInline).Count;
        var enfases =
            PadroesInline.NegritoItalico.Matches(semCodigoInline).Count +
            PadroesInline.Negrito.Matches(semCodigoInline).Count +
            PadroesInline.Italico.Matches(semCodigoInline).Count;

        return new EstatisticasMarkdown(
            TextoForaDeCercas: textoForaDeCercas,
            BlocosDeCodigoFechados: blocosDeCodigoFechados,
            TemCercaAbertaSemFechamento: dentroDeCerca,
            Cabecalhos: cabecalhos,
            Tabelas: tabelas,
            Listas: listas,
            Citacoes: citacoes,
            RegrasHorizontais: regrasHorizontais,
            CodigoInline: codigoInline,
            LinksOuImagens: links + imagens,
            Enfases: enfases);
    }

    private sealed record EstatisticasMarkdown(
        string TextoForaDeCercas,
        int BlocosDeCodigoFechados,
        bool TemCercaAbertaSemFechamento,
        int Cabecalhos,
        int Tabelas,
        int Listas,
        int Citacoes,
        int RegrasHorizontais,
        int CodigoInline,
        int LinksOuImagens,
        int Enfases)
    {
        public int ElementosMarkdownFortes =>
            BlocosDeCodigoFechados + Cabecalhos + Tabelas + Listas + Citacoes + CodigoInline + LinksOuImagens + Enfases;

        public int TotalElementosMarkdown =>
            ElementosMarkdownFortes + RegrasHorizontais;

        public string ResumoElementos()
        {
            var partes = new List<string>();
            if (Cabecalhos > 0) partes.Add($"{Cabecalhos} cabeçalho(s)");
            if (Tabelas > 0) partes.Add($"{Tabelas} tabela(s)");
            if (Listas > 0) partes.Add($"{Listas} item(ns) de lista");
            if (BlocosDeCodigoFechados > 0) partes.Add($"{BlocosDeCodigoFechados} bloco(s) de código");
            if (Citacoes > 0) partes.Add($"{Citacoes} citação(ões)");
            if (LinksOuImagens > 0) partes.Add($"{LinksOuImagens} link(s)/imagem(ns)");
            if (Enfases > 0) partes.Add($"{Enfases} ênfase(s)");
            if (CodigoInline > 0) partes.Add($"{CodigoInline} código(s) inline");
            if (RegrasHorizontais > 0) partes.Add($"{RegrasHorizontais} regra(s) horizontal(is)");

            return string.Join(", ", partes);
        }
    }
}
