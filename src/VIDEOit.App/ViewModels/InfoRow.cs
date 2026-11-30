namespace VIDEOit.App.ViewModels;

/// <summary>One line of the info panel.</summary>
public sealed record InfoRow(string Label, string Value, bool IsHeader = false, string? Link = null)
{
    public bool HasLink => Link is not null;

    public bool IsValue => !IsHeader;
}
