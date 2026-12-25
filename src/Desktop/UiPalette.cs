using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Wtm.Core;

// 窗口、离线网页和独立通知从同一份色表取色。网页只传已登记的配色名。
internal sealed class UiPalette
{
    internal const string FileName = "palettes.json";
    private readonly Dictionary<string,string> colors;
    internal readonly string Css;
    internal readonly string Variables;
    internal bool IsDark => colors["scheme"] == "dark";
    internal readonly Color[] TitleStops;
    internal Color this[string role] => ColorTranslator.FromHtml(colors[role]);

    private UiPalette(string name, Dictionary<string,string> values)
    {
        colors = values;
        foreach (var role in new[]{"sky-edge","sky-soft","sky-mid","sky-glow","paper","popup","ink","muted","accent"})
            if (!values.TryGetValue(role, out var color) || color?.Length != 7)
                throw new InvalidDataException($"配色 {name} 的 {role} 需要不透明色。");
        if (!values.TryGetValue("scheme", out var scheme) || (scheme != "light" && scheme != "dark"))
            throw new InvalidDataException($"配色 {name} 需要指定控件明暗。");
        if (values.Any(p => p.Key != "scheme" && (!Regex.IsMatch(p.Key, @"^[a-z][a-z-]*$") ||
            p.Value == null || !Regex.IsMatch(p.Value, @"^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$"))))
            throw new InvalidDataException($"配色 {name} 包含无效的颜色或名称。");
        // 与 design.css 椭圆渐变的顶边一致，最右端落在光心到中间色的 15/31 处。
        Color glow = this["sky-glow"], mid = this["sky-mid"];
        int Mix(int a, int b) => (a * 16 + b * 15 + 15) / 31;
        TitleStops = new[] { this["sky-edge"], this["sky-soft"], mid, glow,
            Color.FromArgb(Mix(glow.R,mid.R),Mix(glow.G,mid.G),Mix(glow.B,mid.B)) };
        Variables = string.Concat(values.Select(p => "--" + p.Key + ":" + p.Value + ";"));
        Css = (name == Manager.UiThemes[0] ? ":root," : "") + "[data-ui-theme=\"" + name + "\"]{" + Variables + "}";
    }

    internal static Dictionary<string,UiPalette> Read()
    {
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "desktop", FileName);
        var data = Json.Deserialize<Dictionary<string,Dictionary<string,string>>>(File.ReadAllText(path, Encoding.UTF8));
        if (data == null) throw new InvalidDataException("界面配色表为空。");
        var result = new Dictionary<string,UiPalette>();
        foreach (var id in Manager.UiThemes)
        {
            if (!data.TryGetValue(id, out var values) || values == null ||
                !new HashSet<string>(data[Manager.UiThemes[0]].Keys).SetEquals(values.Keys))
                throw new InvalidDataException($"配色 {id} 的颜色项不完整。");
            result.Add(id, new UiPalette(id, values));
        }
        return result;
    }
}
