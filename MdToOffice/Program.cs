using MdToOffice.Models;
using Microsoft.VisualBasic;
using System;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;

class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly()
            .GetName().Version?.ToString(3) ?? "1.0.0";
        Console.Title = $"MdToOffice v{version}";

        var cssStyleCode = File.ReadAllText("Style\\oneNote.css");
        var configFile = File.ReadAllText("Config\\ConfigFile.json");
        var allProfileConfig = System.Text.Json.JsonSerializer.Deserialize<RootConfig>(configFile);
        List<Config> profileConfig = [];
        AdicionarPerfilSeExistir(profileConfig, allProfileConfig, "all");

        string? caminhoArquivoArgumento = null;

        foreach (var item in args)
        {
            switch (item.ToUpper())
            {
                case "FIAP":
                    cssStyleCode = File.ReadAllText("Style\\fiap.css");
                    AdicionarPerfilSeExistir(profileConfig, allProfileConfig, item.ToUpper());
                    break;
                case "FIAP2":
                    cssStyleCode = File.ReadAllText("Style\\fiap2.css");
                    AdicionarPerfilSeExistir(profileConfig, allProfileConfig, item.ToUpper());
                    break;
                case "ABNT":
                    cssStyleCode = File.ReadAllText("Style\\abnt.css");
                    AdicionarPerfilSeExistir(profileConfig, allProfileConfig, item.ToUpper());
                    break;
                case "ONENOTE":
                    cssStyleCode = File.ReadAllText("Style\\oneNote.css");
                    AdicionarPerfilSeExistir(profileConfig, allProfileConfig, item.ToUpper());
                    break;
                default:
                    caminhoArquivoArgumento = item;
                    break;
            }
        }

        var entrada = ResolvedorDeEntrada.ObterEValidar(caminhoArquivoArgumento);
        if (!entrada.Valido || string.IsNullOrEmpty(entrada.ConteudoMarkdown))
        {
            Console.Error.WriteLine($"[ERRO] {entrada.Mensagem}");
            return 1;
        }

        var origemDescricao = entrada.CaminhoArquivo is not null
            ? $"Arquivo ({entrada.CaminhoArquivo})"
            : "Clipboard";
        Console.WriteLine($"[OK] Origem: {origemDescricao} | {entrada.Mensagem}");

        MarkDown markDown = new MarkDown();
        var HtmlConverted = markDown.ConverterParaHtml(entrada.ConteudoMarkdown);


        string html = """
        <!DOCTYPE html>
        <html lang="pt-BR" xml:lang="pt-BR" xmlns="http://www.w3.org/1999/xhtml">
        <head>
            <style>
       
        """ + cssStyleCode + """     


            </style>
        </head>

        <body lang='pt-BR'>
       """ + HtmlConverted + """
        
        <p><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR></p>
        <p><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR></p>
        <p><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR></p>
        <p><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR></p>
        <p><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR></p>
        <p><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR><BR></p>

        </body>
        </html>
        """;

        foreach (var item in profileConfig)
        {
            html = SubstituirTagsHtml(html, item.RemoveTag);
        }

        CopiarHtmlParaClipboard(html);

        Directory.CreateDirectory("Temp");
        File.WriteAllText("Temp/index.html", html);
        Console.WriteLine("[OK] HTML convertido e copiado para a área de transferência.");

        return 0;
    }

    static void AdicionarPerfilSeExistir(List<Config> destinos, RootConfig? rootConfig, string profileName)
    {
        var perfil = GetProfileConfig(rootConfig, profileName);
        if (perfil is not null)
        {
            destinos.Add(perfil);
        }
    }

    static Config? GetProfileConfig(RootConfig? rootConfig, string profileName)
    {
        if (rootConfig?.Config is null)
            return null;

        var profileConfig = rootConfig.Config.FirstOrDefault(c => c.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase));
        return profileConfig;
    }

    static string SubstituirTagsHtml(string htmlBody, List<RemoveTag> config)
    {
        string HtmlConverted = htmlBody;
        foreach (var item in config)
        {
            HtmlConverted = HtmlConverted.Replace(item.Replace, item.To);
        }

        return HtmlConverted;
    }

    static void CopiarHtmlParaClipboard(string html)
    {
        string clipboardHtml = CriarClipboardHtml(html);

        var data = new DataObject();

        // HTML para aplicações como Word
        data.SetData(DataFormats.Html, clipboardHtml);

        // Texto alternativo
        data.SetData(
            DataFormats.Text,
            RemoverTagsHtml(html)
        );

        Clipboard.SetDataObject(data, true);
    }

    static string CriarClipboardHtml(string html)
    {
        const string header =
            "Version:0.9\r\n" +
            "StartHTML:{0:D10}\r\n" +
            "EndHTML:{1:D10}\r\n" +
            "StartFragment:{2:D10}\r\n" +
            "EndFragment:{3:D10}\r\n";

        const string startFragment =
            "<!--StartFragment-->";

        const string endFragment =
            "<!--EndFragment-->";

        string body =
            "<html><body>" +
            startFragment +
            html +
            endFragment +
            "</body></html>";

        int headerLength = string.Format(
            header,
            0,
            0,
            0,
            0
        ).Length;

        int startHtml = headerLength;

        int endHtml = startHtml + body.Length;

        int startFragmentPosition =
            startHtml +
            body.IndexOf(startFragment) +
            startFragment.Length;

        int endFragmentPosition =
            startHtml +
            body.IndexOf(endFragment);

        string result = string.Format(
            header,
            startHtml,
            endHtml,
            startFragmentPosition,
            endFragmentPosition
        ) + body;

        return result;
    }

    static string RemoverTagsHtml(string html)
    {
        return System.Text.RegularExpressions.Regex
            .Replace(html, "<.*?>", string.Empty);
    }
}