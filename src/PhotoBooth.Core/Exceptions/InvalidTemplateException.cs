namespace PhotoBooth.Core.Exceptions;

/// <summary>A template is malformed, or does not fit the number of photos taken.</summary>
public sealed class InvalidTemplateException : Exception
{
    public InvalidTemplateException(string templateId, IReadOnlyList<string> problems)
        : base($"Template '{templateId}' is not usable: {string.Join("; ", problems)}")
    {
        TemplateId = templateId;
        Problems = problems;
    }

    public string TemplateId { get; }

    public IReadOnlyList<string> Problems { get; }
}
