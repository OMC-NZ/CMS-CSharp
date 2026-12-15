namespace CMS_CSharp.Features.Promotions;

internal static class PromotionBannerInput
{
    public static string? Validate(IFormFile? file, string? storedName, bool required)
    {
        if (file is not null && storedName is not null)
            throw new PromotionValidationException("Provide either a banner file or banner_url, not both.");
        if (file is not null)
        {
            if (file.Length == 0 || !file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new PromotionValidationException("banner must be a non-empty image.");
            return null;
        }
        if (storedName is null)
        {
            if (required) throw new PromotionValidationException("A banner file or banner_url filename is required.");
            return null;
        }
        var name = storedName.Trim();
        if (name.Length is 0 or > 255 || name is "." or ".." ||
            name.IndexOfAny(['/', '\\', ':', '?', '#']) >= 0 || name.Any(char.IsControl))
            throw new PromotionValidationException("banner_url must be a filename, not a URL or folder path (maximum 255 characters).");
        return name;
    }
}
