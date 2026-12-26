using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Wtm.Core;

// JavaScript stays in separate files. Preview watches the same manifest used by packaging.
internal sealed class PageAssets(string root)
{
    private const string ManifestFile = "assets.json";
    private string _manifestStamp = "";
    private string[] _modules = Array.Empty<string>();
    private string[] _styles = Array.Empty<string>();

    private string AssetPath(string file) => Path.Combine(root, "desktop", file);
    internal string ReadAsset(string file) => File.ReadAllText(AssetPath(file), Encoding.UTF8);

    private void ReadManifest()
    {
        var stamp = Stamp(ManifestFile);
        if (_manifestStamp == stamp) return;
        var files = Json.Deserialize<Dictionary<string, string[]>>(ReadAsset(ManifestFile));
        var modules = files["modules"];
        var styles = files["styles"];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Only flat, local filenames. The dictionary panel belongs to a different WebView.
        if (!modules.Contains("app.js") || modules.Contains("dictionary-panel.js") || styles.Length == 0 ||
            modules.Any(name => !Regex.IsMatch(name, @"\A[a-z][a-z0-9-]*(?:\.min)?\.js\z") || !names.Add(name)) ||
            styles.Any(name => !Regex.IsMatch(name, @"\A[a-z][a-z0-9-]*\.css\z") || !names.Add(name)))
            throw new InvalidDataException("Invalid desktop asset list.");
        _modules = modules;
        _styles = styles;
        _manifestStamp = stamp;
    }

    internal string Stamp(params string[] files)
    {
        var sb = new StringBuilder();
        foreach (var name in files)
        {
            var fi = new FileInfo(AssetPath(name));
            sb.Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append(fi.Length).Append(',');
        }
        return sb.ToString();
    }

    internal string StyleStamp()
    {
        ReadManifest();
        return Stamp(UiPalette.FileName) + Stamp(_styles);
    }

    internal string PageStamp()
    {
        ReadManifest();
        return _manifestStamp + Stamp("index.html", "brand.png") + Stamp(_modules);
    }

    internal string Styles(Dictionary<string, UiPalette> palettes)
    {
        ReadManifest();
        return string.Concat(palettes.Values.Select(p => p.Css)) + string.Concat(_styles.Select(ReadAsset));
    }

    // Expand only the HTML template once. Inserted content is never another placeholder.
    internal (byte[] Html, Dictionary<string, byte[]> Modules) Build(string state, string styles)
    {
        ReadManifest();
        var fields = new Dictionary<string, string>
        {
            ["{{WTM_NAME}}"] = WtmInfo.Name,
            ["{{WTM_EN}}"] = WtmInfo.EnglishName,
            ["{{WTM_SHORT}}"] = WtmInfo.ShortName,
            ["{{WTM_VERSION}}"] = WtmInfo.Version,
            ["APP_LOGO"] = Convert.ToBase64String(File.ReadAllBytes(AssetPath("brand.png"))),
            ["/*APP_CSS*/"] = styles,
            ["RESTORE_STATE"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(state))
        };
        var page = Regex.Replace(ReadAsset("index.html"), string.Join("|", fields.Keys.Select(Regex.Escape)), m => fields[m.Value]);
        // Take a snapshot before navigation. Requests never consult a path supplied by the browser.
        var modules = _modules.ToDictionary(name => name, name => File.ReadAllBytes(AssetPath(name)), StringComparer.Ordinal);
        return (Encoding.UTF8.GetBytes(page), modules);
    }
}
