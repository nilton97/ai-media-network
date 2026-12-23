using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AIMediaNetwork.Domain;

/// <summary>Comparação de textos sem modelos de IA: rápida, barata e reproduzível.</summary>
public static class TextTools
{
    private static readonly HashSet<string> StopWords =
        ["a", "o", "as", "os", "de", "da", "do", "das", "dos", "e", "em", "no", "na", "nos", "nas", "um", "uma", "que", "para", "por", "com", "se", "the", "of", "to", "in", "and", "for", "is", "on", "with"];

    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static HashSet<string> Terms(string text) =>
        Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1 && !StopWords.Contains(w)).ToHashSet();

    public static int WordCount(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    public static string Fingerprint(string title) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(' ', Terms(title).Order()))))[..32];

    /// <summary>Semelhança de Jaccard sobre as palavras significativas, entre 0 e 1.</summary>
    public static double TermSimilarity(string a, string b)
    {
        var x = Terms(a);
        var y = Terms(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        var common = x.Count(y.Contains);
        return (double)common / (x.Count + y.Count - common);
    }

    /// <summary>Semelhança sobre sequências de três palavras. Deteta texto reaproveitado.</summary>
    public static double ShingleSimilarity(string a, string b)
    {
        var x = Shingles(a);
        var y = Shingles(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        var common = x.Count(y.Contains);
        return (double)common / Math.Min(x.Count, y.Count);
    }

    private static HashSet<string> Shingles(string text)
    {
        var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var set = new HashSet<string>();
        for (var i = 0; i + 2 < words.Length; i++) set.Add($"{words[i]} {words[i + 1]} {words[i + 2]}");
        return set;
    }
}
