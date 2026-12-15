using System.Text.RegularExpressions;
using MySqlConnector;

namespace CMS_CSharp.Features.Promotions;

internal sealed class PromotionBannerSearchService(IConfiguration configuration)
{
    public async Task<IReadOnlyList<PromotionBannerSearchResult>> SearchAsync(
        string? marketName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(marketName))
            throw new PromotionValidationException("The market_name query parameter is required.");

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        var normalized = Regex.Replace(connectionString, @"(?i)Server=([^;,]+),(\d+)", "Server=$1;Port=$2")
            .Replace("Encrypt=True;", "SslMode=Preferred;", StringComparison.OrdinalIgnoreCase)
            .Replace("Encrypt=False;", "SslMode=None;", StringComparison.OrdinalIgnoreCase)
            .Replace("TrustServerCertificate=True;", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("TrustServerCertificate=False;", string.Empty, StringComparison.OrdinalIgnoreCase);
        await using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(normalized)
        {
            TreatTinyAsBoolean = false
        }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT DISTINCT p.banner_url
            FROM Promotions p
            WHERE NULLIF(TRIM(p.banner_url), '') IS NOT NULL
              AND EXISTS (
                  SELECT 1
                  FROM Promotion_Devices pd
                  INNER JOIN Devices d ON d.model = pd.eligible_model
                  WHERE pd.promotion_id = p.id
                    AND d.market_name LIKE CONCAT('%', @marketName, '%') ESCAPE '='
              )
            ORDER BY p.banner_url;
            """, connection);
        var pattern = marketName.Trim().Replace("=", "==", StringComparison.Ordinal)
            .Replace("%", "=%", StringComparison.Ordinal)
            .Replace("_", "=_", StringComparison.Ordinal);
        command.Parameters.AddWithValue("@marketName", pattern);
        var results = new List<PromotionBannerSearchResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            results.Add(new PromotionBannerSearchResult(
                BuildBannerUrl(reader.GetString(0)), reader.GetString(0)));
        return results;
    }

    private string BuildBannerUrl(string storedValue)
    {
        if (Uri.TryCreate(storedValue, UriKind.Absolute, out var existingUrl) &&
            existingUrl.Scheme is "http" or "https")
            return existingUrl.AbsoluteUri;

        var baseUrl = configuration["R2_PUBLIC_ASSETS_URL"]?.TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var publicUrl) ||
            publicUrl.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("R2_PUBLIC_ASSETS_URL must be a valid HTTP(S) URL.");

        var fileName = Path.GetFileName(storedValue.Trim().Replace('\\', '/'));
        return baseUrl + "/banners/Promotions/" + Uri.EscapeDataString(fileName);
    }
}

internal sealed record PromotionBannerSearchResult(
    string BannerUrl,
    [property: System.Text.Json.Serialization.JsonPropertyName("banner_url")] string StoredBannerUrl);
