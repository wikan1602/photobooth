using PhotoBooth.Core.Abstractions;

namespace PhotoBooth.Core.Templates;

/// <param name="TextOverrides">
/// Replacement text per text line of the template, by index. A null entry (or a missing one) keeps the template's text.
/// </param>
public sealed record TemplatePreference(string TemplateId, bool Enabled, bool IsDefault, IReadOnlyList<string?> TextOverrides)
{
    public static TemplatePreference For(string templateId) => new(templateId, Enabled: true, IsDefault: false, []);
}

/// <summary>How the operator's preferences change what guests see. Pure, so it is unit tested.</summary>
public static class TemplatePreferences
{
    /// <summary>The template with the operator's text lines in place of the original ones.</summary>
    public static StripTemplate Apply(StripTemplate template, TemplatePreference? preference)
    {
        if (preference is null || preference.TextOverrides.Count == 0)
        {
            return template;
        }

        var lines = template.TextLines
            .Select((line, i) => i < preference.TextOverrides.Count && preference.TextOverrides[i] is { } text
                ? line with { Text = text }
                : line)
            .ToList();
        return template with { TextLines = lines };
    }

    /// <summary>
    /// What the choose screen lists: enabled templates with the booth's number of photos, the default one first,
    /// then by name. A template without a stored preference is enabled.
    /// </summary>
    public static IReadOnlyList<StripTemplate> ForGuests(
        IEnumerable<StripTemplate> templates, IEnumerable<TemplatePreference> preferences, int shotCount)
    {
        var byId = preferences.GroupBy(p => p.TemplateId).ToDictionary(g => g.Key, g => g.Last());
        return templates
            .Where(t => t.SlotCount == shotCount && (!byId.TryGetValue(t.Id, out var p) || p.Enabled))
            .OrderByDescending(t => byId.TryGetValue(t.Id, out var p) && p.IsDefault)
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => Apply(t, byId.GetValueOrDefault(t.Id)))
            .ToList();
    }
}

/// <summary>
/// Template source the renderer uses: the files on disk with the operator's text lines applied.
/// </summary>
public sealed class PreferredTemplateRepository : ITemplateRepository
{
    private readonly ITemplateRepository _inner;
    private readonly ITemplatePreferencesStore _preferences;

    public PreferredTemplateRepository(ITemplateRepository inner, ITemplatePreferencesStore preferences)
    {
        _inner = inner;
        _preferences = preferences;
    }

    public async Task<IReadOnlyList<StripTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var templates = await _inner.GetAllAsync(cancellationToken);
        var preferences = (await _preferences.GetPreferencesAsync(cancellationToken)).ToDictionary(p => p.TemplateId);
        return templates.Select(t => TemplatePreferences.Apply(t, preferences.GetValueOrDefault(t.Id))).ToList();
    }

    public async Task<StripTemplate?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        var template = await _inner.GetAsync(id, cancellationToken);
        if (template is null)
        {
            return null;
        }

        var preference = (await _preferences.GetPreferencesAsync(cancellationToken)).FirstOrDefault(p => p.TemplateId == id);
        return TemplatePreferences.Apply(template, preference);
    }

    public Task<byte[]> ReadAssetAsync(string templateId, string relativePath, CancellationToken cancellationToken = default) =>
        _inner.ReadAssetAsync(templateId, relativePath, cancellationToken);
}
