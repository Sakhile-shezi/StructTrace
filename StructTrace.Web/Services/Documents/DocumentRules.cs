using System.Globalization;
using System.Text.RegularExpressions;
using StructTrace.Web.Services.Progress;

namespace StructTrace.Web.Services.Documents;

/// <summary>Limits, topics and checks for uploaded PDFs.</summary>
public static partial class DocumentRules
{
    public const int MaxFileBytes = 15 * 1024 * 1024;

    /// <summary>
    /// The most space all PDFs may use together. Neon's free plan has 1 GB, and a full
    /// database would also stop sign-ups and saved progress.
    /// </summary>
    public const long MaxTotalBytes = 600L * 1024 * 1024;

    /// <summary>The value of the "New topic" choice in the topic list.</summary>
    public const string NewTopic = "__new__";

    public static readonly IReadOnlyList<(string Name, IReadOnlyList<string> Topics)> Groups =
    [
        ("AIVisual", ProgressCatalog.AiTopics.Select(t => t.Title).ToList()),
        ("DSAVisual", ProgressCatalog.DsaTopics.Select(t => t.Title).ToList())
    ];

    private static readonly List<string> BuiltIn = Groups.SelectMany(g => g.Topics).ToList();

    public static bool IsBuiltIn(string topic) => BuiltIn.Contains(topic);

    /// <summary>Sorts AIVisual topics first, then DSAVisual, then the made-up ones by name.</summary>
    public static int Order(string topic)
    {
        var index = BuiltIn.IndexOf(topic);
        return index < 0 ? int.MaxValue : index;
    }

    /// <summary>The visualizer page of a topic, or null for a made-up topic.</summary>
    public static string? PageOf(string topic) =>
        ProgressCatalog.AiTopics.Concat(ProgressCatalog.DsaTopics).FirstOrDefault(t => t.Title == topic)?.Url;

    /// <summary>The topic of a visualizer page such as /dsa-visualizer/topic-05-bst/index.html.</summary>
    public static string? TopicOfPage(string? path)
    {
        var folder = TopicFolder().Match(path ?? "");
        if (!folder.Success) return null;

        return ProgressCatalog.AiTopics.Concat(ProgressCatalog.DsaTopics)
            .FirstOrDefault(t => t.Url.StartsWith(folder.Value, StringComparison.OrdinalIgnoreCase))?.Title;
    }

    [GeneratedRegex(@"^/(ai-visualizer/modules|dsa-visualizer)/topic-\d\d-[a-z0-9-]+/", RegexOptions.IgnoreCase)]
    private static partial Regex TopicFolder();

    /// <summary>Uses a topic that already exists when only the capital letters or spaces differ.</summary>
    public static string TidyTopic(string topic, IEnumerable<string> known)
    {
        topic = string.Join(' ', topic.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return BuiltIn.Concat(known)
            .FirstOrDefault(t => string.Equals(t, topic, StringComparison.OrdinalIgnoreCase)) ?? topic;
    }

    /// <summary>Looks at the file itself, because anybody can rename a file to .pdf.</summary>
    public static bool IsPdf(ReadOnlySpan<byte> content) => content.StartsWith("%PDF-"u8);

    /// <summary>A safe name that ends in .pdf and fits in the database.</summary>
    public static string TidyFileName(string? name)
    {
        name = (name ?? "").Replace('\\', '/').Split('/')[^1];
        name = new string(name.Where(c => !char.IsControl(c) && !"<>:\"|?*".Contains(c)).ToArray()).Trim();
        if (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Trim(' ', '.');
        if (name.Length == 0) name = "document";
        if (name.Length > 150) name = name[..150];
        return name + ".pdf";
    }

    /// <summary>A readable title from a file name: "week_3-trees.pdf" becomes "week 3-trees".</summary>
    public static string TitleFromFileName(string fileName) =>
        TidyFileName(fileName)[..^4].Replace('_', ' ').Trim();

    public static string Size(long bytes) => bytes < 1024 * 1024
        ? $"{Math.Max(1, bytes / 1024)} KB"
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.0} MB");
}
