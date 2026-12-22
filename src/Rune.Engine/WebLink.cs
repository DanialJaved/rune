namespace Rune.Engine;

/// <summary>Web destinations suitable for explicit confirmation in the reader.</summary>
public static class WebLink
{
    public static Uri? Parse(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 8192 ||
            target.Any(c => c == '\\' || char.IsControl(c) ||
                char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
            return null;

        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return null;

        try
        {
            // Show and launch the same ASCII host, including internationalized names.
            return new UriBuilder(uri) { Host = uri.IdnHost }.Uri;
        }
        catch (UriFormatException) { return null; }
        catch (ArgumentException) { return null; }
    }
}
