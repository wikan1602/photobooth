using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Templates;

namespace PhotoBooth.Infrastructure.Templates;

/// <summary>
/// Loads templates from <c>{root}/{id}/template.json</c>, with the images a template uses stored next to it.
/// A template that cannot be parsed, fails validation, or refers to a missing image is skipped and reported in
/// <see cref="LoadErrors"/>; one bad file never takes the kiosk down.
/// </summary>
public sealed class JsonTemplateRepository : ITemplateRepository
{
    public const string TemplateFileName = "template.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // catches typos like "cornerRadious"
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _root;
    private readonly ILogger<JsonTemplateRepository> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, StripTemplate>? _templates;
    private List<string> _errors = [];

    public JsonTemplateRepository(string rootDirectory, ILogger<JsonTemplateRepository> logger)
    {
        _root = Path.GetFullPath(rootDirectory);
        _logger = logger;
    }

    /// <summary>Why templates were skipped during the last load (empty when everything loaded).</summary>
    public IReadOnlyList<string> LoadErrors
    {
        get
        {
            lock (_errors)
            {
                return _errors.ToArray();
            }
        }
    }

    public async Task<IReadOnlyList<StripTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await EnsureLoadedAsync(cancellationToken);
        return loaded.Values.OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<StripTemplate?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        var loaded = await EnsureLoadedAsync(cancellationToken);
        return loaded.GetValueOrDefault(id);
    }

    public async Task<byte[]> ReadAssetAsync(string templateId, string relativePath, CancellationToken cancellationToken = default)
    {
        if (!TemplateValidator.IsSafeAssetPath(relativePath))
        {
            throw new ArgumentException($"'{relativePath}' is not a safe relative image path.", nameof(relativePath));
        }

        var folder = Path.GetFullPath(Path.Combine(_root, templateId));
        var file = Path.GetFullPath(Path.Combine(folder, relativePath));
        if (!IsInside(folder, file) || !IsInside(_root, folder))
        {
            throw new ArgumentException($"'{relativePath}' escapes the template folder.", nameof(relativePath));
        }

        return await File.ReadAllBytesAsync(file, cancellationToken);
    }

    /// <summary>Forgets what was loaded so the next call re-reads the folder (used after the admin edits templates).</summary>
    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _templates = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, StripTemplate>> EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _templates ??= await LoadAllAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, StripTemplate>> LoadAllAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, StripTemplate>(StringComparer.Ordinal);
        var errors = new List<string>();

        if (!Directory.Exists(_root))
        {
            errors.Add($"The templates folder does not exist: {_root}");
        }
        else
        {
            foreach (var folder in Directory.EnumerateDirectories(_root).Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = Path.Combine(folder, TemplateFileName);
                if (!File.Exists(file))
                {
                    continue;
                }

                var folderName = Path.GetFileName(folder);
                var (template, problems) = await TryLoadAsync(folder, file, folderName, cancellationToken);
                if (template is not null)
                {
                    result.Add(template.Id, template);
                }
                else
                {
                    errors.AddRange(problems.Select(p => $"{folderName}: {p}"));
                }
            }
        }

        foreach (var error in errors)
        {
            _logger.LogError("Template skipped. {Problem}", error);
        }

        _logger.LogInformation("Loaded {Count} template(s) from {Root}", result.Count, _root);
        lock (_errors)
        {
            _errors = errors;
        }

        return result;
    }

    private static async Task<(StripTemplate? Template, List<string> Problems)> TryLoadAsync(
        string folder, string file, string folderName, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        StripTemplate? template;
        try
        {
            var json = await File.ReadAllTextAsync(file, cancellationToken);
            template = JsonSerializer.Deserialize<StripTemplate>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            problems.Add($"{TemplateFileName} is not valid: {ex.Message}");
            return (null, problems);
        }
        catch (IOException ex)
        {
            problems.Add($"{TemplateFileName} could not be read: {ex.Message}");
            return (null, problems);
        }

        if (template is null)
        {
            problems.Add($"{TemplateFileName} is empty");
            return (null, problems);
        }

        problems.AddRange(TemplateValidator.Validate(template));
        if (!string.Equals(template.Id, folderName, StringComparison.Ordinal))
        {
            problems.Add($"the id '{template.Id}' must match the folder name '{folderName}'");
        }

        if (problems.Count == 0)
        {
            foreach (var asset in AssetsOf(template))
            {
                if (!File.Exists(Path.Combine(folder, asset)))
                {
                    problems.Add($"the image '{asset}' is missing");
                }
            }
        }

        return problems.Count == 0 ? (template, problems) : (null, problems);
    }

    private static IEnumerable<string> AssetsOf(StripTemplate template)
    {
        if (template.Background.Image is { } background)
        {
            yield return background;
        }

        if (template.Overlay is { } overlay)
        {
            yield return overlay;
        }

        if (template.Logo is { } logo)
        {
            yield return logo.Image;
        }
    }

    private static bool IsInside(string folder, string path) =>
        path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
