using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace OpenScct.Launcher.UI;

/// <summary>The licences of everything inside the exe, as one text.</summary>
public static class ThirdPartyNotices
{
    private const string Prefix = "OpenScct.Launcher.UI.licenses.";

    public static string Text()
    {
        Assembly assembly = typeof(ThirdPartyNotices).Assembly;
        var text = new StringBuilder();
        // The list of sources comes first. It says which text belongs to what.
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
            .OrderBy(n => n != Prefix + "SOURCES.txt").ThenBy(n => n, StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            string title = name[Prefix.Length..];
            text.AppendLine(title).AppendLine(new string('-', title.Length)).AppendLine().AppendLine(reader.ReadToEnd().ReplaceLineEndings()).AppendLine();
        }

        return text.ToString();
    }
}
