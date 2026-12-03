using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Generates a native .docx file (WordprocessingML) directly from a Markdown string.
/// No HTML is used; the Markdown is parsed into OOXML paragraphs, headings, tables,
/// lists, code blocks, and horizontal rules.
/// </summary>
internal static class DocxWriter
{
    public static void Salvar(string markdown, string destPath)
    {
        var body = ConverterParaBody(markdown);

        var documentXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document" +
            " xmlns:wpc=\"http://schemas.microsoft.com/office/word/2010/wordprocessingCanvas\"" +
            " xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"" +
            " xmlns:o=\"urn:schemas-microsoft-com:office:office\"" +
            " xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"" +
            " xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"" +
            " xmlns:v=\"urn:schemas-microsoft-com:vml\"" +
            " xmlns:wp14=\"http://schemas.microsoft.com/office/word/2010/wordprocessingDrawing\"" +
            " xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"" +
            " xmlns:w10=\"urn:schemas-microsoft-com:office:word\"" +
            " xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"" +
            " xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\"" +
            " xmlns:wpg=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\"" +
            " xmlns:wpi=\"http://schemas.microsoft.com/office/word/2010/wordprocessingInk\"" +
            " xmlns:wne=\"http://schemas.microsoft.com/office/word/2006/wordml\"" +
            " xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"" +
            " mc:Ignorable=\"w14 wp14\">" +
            "<w:body>" +
            body +
            "<w:sectPr/>" +
            "</w:body></w:document>";

        var stylesXml = CriarStylesXml();
        var numberingXml = CriarNumberingXml();

        var contentTypesXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>" +
            "<Override PartName=\"/word/numbering.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml\"/>" +
            "</Types>";

        var rootRelsXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>";

        var documentRelsXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/>" +
            "</Relationships>";

        using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false);

        EscreverEntrada(zip, "[Content_Types].xml", contentTypesXml);
        EscreverEntrada(zip, "_rels/.rels", rootRelsXml);
        EscreverEntrada(zip, "word/document.xml", documentXml);
        EscreverEntrada(zip, "word/styles.xml", stylesXml);
        EscreverEntrada(zip, "word/numbering.xml", numberingXml);
        EscreverEntrada(zip, "word/_rels/document.xml.rels", documentRelsXml);
    }

    // ── Body builder ────────────────────────────────────────────────────────

    private static string ConverterParaBody(string markdown)
    {
        var cursor = CursorDeLinhas.DoTexto(markdown);
        var sb = new StringBuilder();

        cursor.PularLinhasEmBranco();
        while (cursor.TemMais())
        {
            sb.Append(ConverterProximoBloco(cursor));
            cursor.PularLinhasEmBranco();
        }

        return sb.ToString();
    }

    private static string ConverterProximoBloco(CursorDeLinhas cursor)
    {
        var linha = cursor.LinhaAtual();

        if (PadroesMarkdown.AberturaDeCerca.IsMatch(linha))
            return ConverterBlocoDeCodigo(cursor);

        if (PadroesMarkdown.Cabecalho.IsMatch(linha))
            return ConverterCabecalho(cursor);

        if (PadroesMarkdown.RegraHorizontal.IsMatch(linha))
            return ConverterRegraHorizontal(cursor);

        if (PadroesMarkdown.Citacao.IsMatch(linha))
            return ConverterCitacao(cursor);

        if (LinhaDeTabela.IniciaTabela(linha, cursor.ProximaLinha()))
            return ConverterTabela(cursor);

        if (PadroesMarkdown.ItemNaoOrdenado.IsMatch(linha) && !PadroesMarkdown.RegraHorizontal.IsMatch(linha))
            return ConverterLista(cursor, PadroesMarkdown.ItemNaoOrdenado, numerada: false);

        if (PadroesMarkdown.ItemOrdenado.IsMatch(linha))
            return ConverterLista(cursor, PadroesMarkdown.ItemOrdenado, numerada: true);

        return ConverterParagrafo(cursor);
    }

    // ── Block converters ────────────────────────────────────────────────────

    private static string ConverterCabecalho(CursorDeLinhas cursor)
    {
        var linha = cursor.LinhaAtual();
        cursor.Avancar();

        var marcadores = PadroesMarkdown.Grupo(PadroesMarkdown.Cabecalho, linha, 1);
        var texto = PadroesMarkdown.Grupo(PadroesMarkdown.Cabecalho, linha, 2);
        var nivel = marcadores.Length;

        var runs = ConverterInlineParaRuns(texto);
        return $"<w:p><w:pPr><w:pStyle w:val=\"Heading{nivel}\"/></w:pPr>{runs}</w:p>";
    }

    private static string ConverterRegraHorizontal(CursorDeLinhas cursor)
    {
        cursor.Avancar();
        // Horizontal rule as a paragraph with a bottom border
        return
            "<w:p><w:pPr>" +
            "<w:pBdr><w:bottom w:val=\"single\" w:sz=\"6\" w:space=\"1\" w:color=\"auto\"/></w:pBdr>" +
            "</w:pPr></w:p>";
    }

    private static string ConverterBlocoDeCodigo(CursorDeLinhas cursor)
    {
        cursor.Avancar(); // skip opening fence
        var linhas = new List<string>();

        while (cursor.TemMais() && !PadroesMarkdown.FechamentoDeCerca.IsMatch(cursor.LinhaAtual()))
        {
            linhas.Add(cursor.LinhaAtual());
            cursor.Avancar();
        }

        if (cursor.TemMais())
            cursor.Avancar(); // skip closing fence

        var sb = new StringBuilder();
        foreach (var l in linhas)
        {
            var texto = XmlEsc(l);
            sb.Append(
                "<w:p><w:pPr><w:pStyle w:val=\"CodeBlock\"/></w:pPr>" +
                $"<w:r><w:rPr><w:rStyle w:val=\"CodeChar\"/></w:rPr><w:t xml:space=\"preserve\">{texto}</w:t></w:r>" +
                "</w:p>");
        }

        return sb.ToString();
    }

    private static string ConverterCitacao(CursorDeLinhas cursor)
    {
        // Collect the inner markdown
        var linhas = new List<string>();
        while (cursor.TemMais() && PadroesMarkdown.Citacao.IsMatch(cursor.LinhaAtual()))
        {
            var sem = PadroesMarkdown.Citacao.Replace(cursor.LinhaAtual(), string.Empty, 1);
            linhas.Add(sem);
            cursor.Avancar();
        }

        var markdownInterno = string.Join("\n", linhas);
        var cursorInterno = CursorDeLinhas.DoTexto(markdownInterno);
        var sb = new StringBuilder();

        cursorInterno.PularLinhasEmBranco();
        while (cursorInterno.TemMais())
        {
            // Wrap each inner block as a Quote-styled paragraph
            var bloco = ConverterProximoBloco(cursorInterno);
            // Replace the first <w:p> with a Quote-styled one
            sb.Append(InjetarEstiloNoPrimeiroP(bloco, "Quote"));
            cursorInterno.PularLinhasEmBranco();
        }

        return sb.ToString();
    }

    private static string ConverterLista(CursorDeLinhas cursor, Regex padraoDoItem, bool numerada)
    {
        var sb = new StringBuilder();
        var numId = numerada ? "2" : "1";
        var ilvl = "0";

        while (cursor.TemMais())
        {
            var linha = cursor.LinhaAtual();
            if (!padraoDoItem.IsMatch(linha) || PadroesMarkdown.RegraHorizontal.IsMatch(linha))
                break;

            var texto = PadroesMarkdown.Grupo(padraoDoItem, linha, 1).Trim();
            cursor.Avancar();

            var runs = ConverterInlineParaRuns(texto);
            sb.Append(
                "<w:p>" +
                "<w:pPr>" +
                "<w:pStyle w:val=\"ListParagraph\"/>" +
                $"<w:numPr><w:ilvl w:val=\"{ilvl}\"/><w:numId w:val=\"{numId}\"/></w:numPr>" +
                "</w:pPr>" +
                runs +
                "</w:p>");
        }

        return sb.ToString();
    }

    private static string ConverterTabela(CursorDeLinhas cursor)
    {
        var linhaCabecalho = LinhaDeTabela.Ler(cursor.LinhaAtual());
        cursor.Avancar();
        var linhaDelimitador = LinhaDeTabela.Ler(cursor.LinhaAtual());
        cursor.Avancar();
        var alinhamentos = AlinhamentosDeColuna.Ler(linhaDelimitador);

        var sb = new StringBuilder();
        sb.Append("<w:tbl>");
        sb.Append(
            "<w:tblPr>" +
            "<w:tblStyle w:val=\"TableGrid\"/>" +
            "<w:tblW w:w=\"0\" w:type=\"auto\"/>" +
            "</w:tblPr>");

        // Header row
        sb.Append(MontarLinhaDeTabela(linhaCabecalho, alinhamentos, cabecalho: true));

        // Body rows
        while (cursor.TemMais() && !string.IsNullOrWhiteSpace(cursor.LinhaAtual()) && !PadroesMarkdown.IniciaBlocoEspecial(cursor.LinhaAtual()))
        {
            var linhaCorpo = LinhaDeTabela.Ler(cursor.LinhaAtual());
            cursor.Avancar();
            sb.Append(MontarLinhaDeTabela(linhaCorpo, alinhamentos, cabecalho: false));
        }

        sb.Append("</w:tbl>");
        return sb.ToString();
    }

    private static string MontarLinhaDeTabela(LinhaDeTabela linha, AlinhamentosDeColuna alinhamentos, bool cabecalho)
    {
        var sb = new StringBuilder();
        sb.Append("<w:tr>");

        if (cabecalho)
            sb.Append("<w:trPr><w:tblHeader/></w:trPr>");

        for (var col = 0; col < alinhamentos.QuantidadeDeColunas(); col++)
        {
            var texto = linha.Celula(col);
            var jc = AlinhamentoParaJc(alinhamentos.Atributo(col));
            var runs = ConverterInlineParaRuns(texto);

            sb.Append("<w:tc>");
            sb.Append("<w:tcPr><w:tcW w:w=\"0\" w:type=\"auto\"/></w:tcPr>");
            sb.Append("<w:p>");
            if (jc != null || cabecalho)
            {
                sb.Append("<w:pPr>");
                if (jc != null) sb.Append($"<w:jc w:val=\"{jc}\"/>");
                if (cabecalho) sb.Append("<w:rPr><w:b/></w:rPr>");
                sb.Append("</w:pPr>");
            }

            if (cabecalho)
            {
                // Bold runs in header
                sb.Append(ConverterInlineParaRuns(texto, boldOverride: true));
            }
            else
            {
                sb.Append(runs);
            }

            sb.Append("</w:p></w:tc>");
        }

        sb.Append("</w:tr>");
        return sb.ToString();
    }

    private static string? AlinhamentoParaJc(string atributo)
    {
        if (atributo.Contains("center")) return "center";
        if (atributo.Contains("right")) return "right";
        if (atributo.Contains("left")) return "left";
        return null;
    }

    private static string ConverterParagrafo(CursorDeLinhas cursor)
    {
        var linhas = new List<string>();

        do
        {
            var l = cursor.LinhaAtual().Trim();
            linhas.Add(l);
            cursor.Avancar();
        }
        while (cursor.TemMais()
            && !string.IsNullOrWhiteSpace(cursor.LinhaAtual())
            && !PadroesMarkdown.IniciaBlocoEspecial(cursor.LinhaAtual())
            && !LinhaDeTabela.IniciaTabela(cursor.LinhaAtual(), cursor.ProximaLinha()));

        var texto = string.Join(" ", linhas);
        var runs = ConverterInlineParaRuns(texto);

        return $"<w:p><w:pPr><w:pStyle w:val=\"BodyText\"/></w:pPr>{runs}</w:p>";
    }

    // ── Inline → runs ────────────────────────────────────────────────────────

    private static string ConverterInlineParaRuns(string markdown, bool boldOverride = false)
    {
        // We process inline elements into a list of segments with formatting flags
        var segmentos = AnalisarInline(markdown);
        var sb = new StringBuilder();

        foreach (var seg in segmentos)
        {
            var bold = seg.Negrito || boldOverride;
            var italic = seg.Italico;
            var code = seg.Codigo;
            var link = seg.Link;

            sb.Append("<w:r>");
            sb.Append("<w:rPr>");
            if (bold) sb.Append("<w:b/>");
            if (italic) sb.Append("<w:i/>");
            if (code) sb.Append("<w:rStyle w:val=\"CodeChar\"/>");
            sb.Append("</w:rPr>");

            if (link != null)
            {
                // Hyperlink text — inline the text as a run (no external rel needed for display)
                sb.Append($"<w:t xml:space=\"preserve\">{XmlEsc(seg.Texto)}</w:t>");
            }
            else
            {
                sb.Append($"<w:t xml:space=\"preserve\">{XmlEsc(seg.Texto)}</w:t>");
            }

            sb.Append("</w:r>");
        }

        return sb.ToString();
    }

    // ── Inline parser ────────────────────────────────────────────────────────

    private static readonly Regex InlinePattern = new(
        @"!\[([^\]]*)\]\(([^)]*)\)" +     // image  (group 1=alt, 2=src)
        @"|`([^`\n]+)`" +                  // code   (group 3)
        @"|\[([^\]]+)\]\(([^)]*)\)" +      // link   (group 4=text, 5=href)
        @"|\*\*\*(.+?)\*\*\*" +            // bold+italic (group 6)
        @"|___(.+?)___" +                  // bold+italic (group 7)
        @"|\*\*(.+?)\*\*" +               // bold (group 8)
        @"|__(.+?)__" +                   // bold (group 9)
        @"|\*(.+?)\*" +                   // italic (group 10)
        @"|_(.+?)_",                       // italic (group 11)
        RegexOptions.Singleline);

    private static List<SegmentoInline> AnalisarInline(string texto)
    {
        var resultado = new List<SegmentoInline>();
        var posicao = 0;

        foreach (Match m in InlinePattern.Matches(texto))
        {
            // Text before this match
            if (m.Index > posicao)
                resultado.Add(new SegmentoInline(texto[posicao..m.Index]));

            posicao = m.Index + m.Length;

            if (m.Groups[1].Success) // image: show alt text
            {
                resultado.Add(new SegmentoInline(m.Groups[1].Value));
            }
            else if (m.Groups[3].Success) // inline code
            {
                resultado.Add(new SegmentoInline(m.Groups[3].Value) { Codigo = true });
            }
            else if (m.Groups[4].Success) // link
            {
                resultado.Add(new SegmentoInline(m.Groups[4].Value) { Link = m.Groups[5].Value });
            }
            else if (m.Groups[6].Success) // ***bold+italic***
            {
                foreach (var s in AnalisarInline(m.Groups[6].Value))
                {
                    s.Negrito = true;
                    s.Italico = true;
                    resultado.Add(s);
                }
            }
            else if (m.Groups[7].Success) // ___bold+italic___
            {
                foreach (var s in AnalisarInline(m.Groups[7].Value))
                {
                    s.Negrito = true;
                    s.Italico = true;
                    resultado.Add(s);
                }
            }
            else if (m.Groups[8].Success) // **bold**
            {
                foreach (var s in AnalisarInline(m.Groups[8].Value))
                {
                    s.Negrito = true;
                    resultado.Add(s);
                }
            }
            else if (m.Groups[9].Success) // __bold__
            {
                foreach (var s in AnalisarInline(m.Groups[9].Value))
                {
                    s.Negrito = true;
                    resultado.Add(s);
                }
            }
            else if (m.Groups[10].Success) // *italic*
            {
                foreach (var s in AnalisarInline(m.Groups[10].Value))
                {
                    s.Italico = true;
                    resultado.Add(s);
                }
            }
            else if (m.Groups[11].Success) // _italic_
            {
                foreach (var s in AnalisarInline(m.Groups[11].Value))
                {
                    s.Italico = true;
                    resultado.Add(s);
                }
            }
        }

        // Remaining text after last match
        if (posicao < texto.Length)
            resultado.Add(new SegmentoInline(texto[posicao..]));

        return resultado;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static string InjetarEstiloNoPrimeiroP(string ooxml, string estilo)
    {
        // Inject a <w:pStyle> into the first <w:pPr> (or add one) in the fragment
        const string marcador = "<w:p>";
        var idx = ooxml.IndexOf(marcador, StringComparison.Ordinal);
        if (idx < 0) return ooxml;

        var apos = idx + marcador.Length;
        var pPrTag = "<w:pPr>";
        var pStyleTag = $"<w:pStyle w:val=\"{estilo}\"/>";

        if (ooxml[apos..].StartsWith(pPrTag, StringComparison.Ordinal))
        {
            // Insert the style as first child of existing <w:pPr>
            return ooxml[..(apos + pPrTag.Length)] +
                   pStyleTag +
                   ooxml[(apos + pPrTag.Length)..];
        }
        else
        {
            // Wrap with a new <w:pPr>
            return ooxml[..apos] +
                   $"<w:pPr>{pStyleTag}</w:pPr>" +
                   ooxml[apos..];
        }
    }

    private static string XmlEsc(string texto)
    {
        return texto
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");
    }

    private static void EscreverEntrada(ZipArchive zip, string nome, string conteudo)
    {
        var entry = zip.CreateEntry(nome, CompressionLevel.Fastest);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(conteudo);
        stream.Write(bytes, 0, bytes.Length);
    }

    // ── Styles XML ───────────────────────────────────────────────────────────

    private static string CriarStylesXml()
    {
        const string ns =
            " xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"" +
            " xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\"";

        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            $"<w:styles{ns} w:docDefaults=\"\">" +

            // Default paragraph + run fonts (Calibri 11pt)
            "<w:docDefaults>" +
            "<w:rPrDefault><w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "<w:color w:val=\"1F2328\"/>" +
            "<w:lang w:val=\"pt-BR\" w:eastAsia=\"pt-BR\" w:bidi=\"ar-SA\"/>" +
            "</w:rPr></w:rPrDefault>" +
            "<w:pPrDefault><w:pPr>" +
            "<w:spacing w:after=\"120\" w:line=\"276\" w:lineRule=\"auto\"/>" +
            "</w:pPr></w:pPrDefault>" +
            "</w:docDefaults>" +

            // Normal (base for everything)
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\">" +
            "<w:name w:val=\"Normal\"/>" +
            "<w:pPr><w:spacing w:after=\"120\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "<w:color w:val=\"1F2328\"/>" +
            "</w:rPr>" +
            "</w:style>" +

            // Body Text — used for every regular paragraph
            "<w:style w:type=\"paragraph\" w:styleId=\"BodyText\">" +
            "<w:name w:val=\"Body Text\"/><w:basedOn w:val=\"Normal\"/>" +
            "<w:pPr><w:spacing w:after=\"120\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "<w:color w:val=\"1F2328\"/>" +
            "</w:rPr>" +
            "</w:style>" +

            // Heading 1-6
            CriarEstiloCabecalho(1, "2E74B5", "32", bold: true,  spaceBefore: "240", spaceAfter: "80") +
            CriarEstiloCabecalho(2, "2E74B5", "26", bold: true,  spaceBefore: "200", spaceAfter: "60") +
            CriarEstiloCabecalho(3, "2E74B5", "24", bold: true,  spaceBefore: "180", spaceAfter: "40") +
            CriarEstiloCabecalho(4, "2E74B5", "22", bold: true,  spaceBefore: "160", spaceAfter: "40") +
            CriarEstiloCabecalho(5, "595959", "22", bold: false, spaceBefore: "160", spaceAfter: "40") +
            CriarEstiloCabecalho(6, "595959", "22", bold: false, spaceBefore: "160", spaceAfter: "40") +

            // Quote (blockquote) — indented with left border, muted italic
            "<w:style w:type=\"paragraph\" w:styleId=\"Quote\">" +
            "<w:name w:val=\"Quote\"/><w:basedOn w:val=\"Normal\"/>" +
            "<w:pPr>" +
            "<w:spacing w:before=\"60\" w:after=\"60\"/>" +
            "<w:ind w:left=\"720\" w:right=\"360\"/>" +
            "<w:pBdr><w:left w:val=\"single\" w:sz=\"12\" w:space=\"4\" w:color=\"AAAAAA\"/></w:pBdr>" +
            "</w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "<w:color w:val=\"595959\"/><w:i/><w:iCs/>" +
            "</w:rPr>" +
            "</w:style>" +

            // Code block — monospace, grey background, tight spacing
            "<w:style w:type=\"paragraph\" w:styleId=\"CodeBlock\">" +
            "<w:name w:val=\"Code Block\"/><w:basedOn w:val=\"Normal\"/>" +
            "<w:pPr>" +
            "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F6F8FA\"/>" +
            "<w:spacing w:before=\"80\" w:after=\"80\" w:line=\"240\" w:lineRule=\"auto\"/>" +
            "<w:ind w:left=\"360\" w:right=\"360\"/>" +
            "<w:pBdr>" +
            "<w:top w:val=\"single\" w:sz=\"2\" w:space=\"4\" w:color=\"E1E4E8\"/>" +
            "<w:left w:val=\"single\" w:sz=\"2\" w:space=\"4\" w:color=\"E1E4E8\"/>" +
            "<w:bottom w:val=\"single\" w:sz=\"2\" w:space=\"4\" w:color=\"E1E4E8\"/>" +
            "<w:right w:val=\"single\" w:sz=\"2\" w:space=\"4\" w:color=\"E1E4E8\"/>" +
            "</w:pBdr>" +
            "</w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Courier New\" w:hAnsi=\"Courier New\" w:cs=\"Courier New\"/>" +
            "<w:sz w:val=\"18\"/><w:szCs w:val=\"18\"/>" +
            "<w:color w:val=\"24292E\"/>" +
            "</w:rPr>" +
            "</w:style>" +

            // Code inline character style
            "<w:style w:type=\"character\" w:styleId=\"CodeChar\">" +
            "<w:name w:val=\"Code Char\"/>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Courier New\" w:hAnsi=\"Courier New\" w:cs=\"Courier New\"/>" +
            "<w:sz w:val=\"20\"/><w:szCs w:val=\"20\"/>" +
            "<w:color w:val=\"C7254E\"/>" +
            "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F9F2F4\"/>" +
            "</w:rPr>" +
            "</w:style>" +

            // Table Grid — full borders, body text inside cells
            "<w:style w:type=\"table\" w:styleId=\"TableGrid\">" +
            "<w:name w:val=\"Table Grid\"/>" +
            "<w:tblPr>" +
            "<w:tblBorders>" +
            "<w:top w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CCCCCC\"/>" +
            "<w:left w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CCCCCC\"/>" +
            "<w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CCCCCC\"/>" +
            "<w:right w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CCCCCC\"/>" +
            "<w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CCCCCC\"/>" +
            "<w:insideV w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CCCCCC\"/>" +
            "</w:tblBorders>" +
            "<w:tblCellMar>" +
            "<w:top w:w=\"80\" w:type=\"dxa\"/>" +
            "<w:left w:w=\"108\" w:type=\"dxa\"/>" +
            "<w:bottom w:w=\"80\" w:type=\"dxa\"/>" +
            "<w:right w:w=\"108\" w:type=\"dxa\"/>" +
            "</w:tblCellMar>" +
            "</w:tblPr>" +
            "<w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "</w:rPr>" +
            "</w:style>" +

            // Table Header Row character style — bold, dark background
            "<w:style w:type=\"character\" w:styleId=\"TableHeaderChar\">" +
            "<w:name w:val=\"Table Header Char\"/>" +
            "<w:rPr><w:b/><w:bCs/></w:rPr>" +
            "</w:style>" +

            // List Paragraph — used for both bullet and numbered list items
            "<w:style w:type=\"paragraph\" w:styleId=\"ListParagraph\">" +
            "<w:name w:val=\"List Paragraph\"/><w:basedOn w:val=\"Normal\"/>" +
            "<w:pPr>" +
            "<w:spacing w:before=\"0\" w:after=\"60\"/>" +
            "<w:ind w:left=\"720\" w:hanging=\"360\"/>" +
            "</w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
            "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "<w:color w:val=\"1F2328\"/>" +
            "</w:rPr>" +
            "</w:style>" +

            "</w:styles>";
    }

    // ── Numbering XML ─────────────────────────────────────────────────────────

    private static string CriarNumberingXml()
    {
        const string ns =
            " xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

        // abstractNumId 1 = bullet list, abstractNumId 2 = decimal list
        // numId 1 references abstractNumId 1 (bullet), numId 2 references abstractNumId 2 (decimal)
        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            $"<w:numbering{ns}>" +

            // Abstract numbering: bullet (id=1)
            "<w:abstractNum w:abstractNumId=\"1\">" +
            "<w:multiLevelType w:val=\"hybridMultilevel\"/>" +
            "<w:lvl w:ilvl=\"0\">" +
            "<w:start w:val=\"1\"/>" +
            "<w:numFmt w:val=\"bullet\"/>" +
            "<w:lvlText w:val=\"•\"/>" +
            "<w:lvlJc w:val=\"left\"/>" +
            "<w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr>" +
            "<w:rPr><w:rFonts w:ascii=\"Symbol\" w:hAnsi=\"Symbol\" w:hint=\"default\"/></w:rPr>" +
            "</w:lvl>" +
            "</w:abstractNum>" +

            // Abstract numbering: decimal (id=2)
            "<w:abstractNum w:abstractNumId=\"2\">" +
            "<w:multiLevelType w:val=\"hybridMultilevel\"/>" +
            "<w:lvl w:ilvl=\"0\">" +
            "<w:start w:val=\"1\"/>" +
            "<w:numFmt w:val=\"decimal\"/>" +
            "<w:lvlText w:val=\"%1.\"/>" +
            "<w:lvlJc w:val=\"left\"/>" +
            "<w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr>" +
            "</w:lvl>" +
            "</w:abstractNum>" +

            // Concrete numbering instances
            "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"1\"/></w:num>" +
            "<w:num w:numId=\"2\"><w:abstractNumId w:val=\"2\"/></w:num>" +

            "</w:numbering>";
    }

    private static string CriarEstiloCabecalho(
        int nivel, string cor, string tamanho, bool bold,
        string spaceBefore, string spaceAfter)
    {
        var negrito = bold ? "<w:b/><w:bCs/>" : string.Empty;
        return
            $"<w:style w:type=\"paragraph\" w:styleId=\"Heading{nivel}\">" +
            $"<w:name w:val=\"heading {nivel}\"/><w:basedOn w:val=\"Normal\"/>" +
            "<w:pPr>" +
            "<w:keepNext/><w:keepLines/>" +
            $"<w:spacing w:before=\"{spaceBefore}\" w:after=\"{spaceAfter}\"/>" +
            "</w:pPr>" +
            "<w:rPr>" +
            "<w:rFonts w:ascii=\"Calibri Light\" w:hAnsi=\"Calibri Light\" w:cs=\"Calibri Light\"/>" +
            $"{negrito}" +
            $"<w:color w:val=\"{cor}\"/>" +
            $"<w:sz w:val=\"{tamanho}\"/><w:szCs w:val=\"{tamanho}\"/>" +
            "</w:rPr>" +
            "</w:style>";
    }
}

// ── Segment model ────────────────────────────────────────────────────────────

internal sealed class SegmentoInline
{
    public string Texto { get; }
    public bool Negrito { get; set; }
    public bool Italico { get; set; }
    public bool Codigo { get; set; }
    public string? Link { get; set; }

    public SegmentoInline(string texto)
    {
        Texto = texto;
    }
}
