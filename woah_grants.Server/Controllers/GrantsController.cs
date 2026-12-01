using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace woah_grants.Server.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class GrantsController : ControllerBase
    {
        // USAspending award type codes for grants: 02 block, 03 formula, 04 project, 05 cooperative agreement
        private static readonly string[] GrantTypeCodes = ["02", "03", "04", "05"];

        private static readonly string[] Fields =
        [
            "Award ID", "Recipient Name", "Award Amount", "Description",
            "Awarding Agency", "Base Obligation Date", "Start Date", "End Date", "Recipient Location"
        ];

        private static readonly HashSet<string> StateCodes = new(StringComparer.OrdinalIgnoreCase)
        {
            "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA",
            "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD",
            "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ",
            "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC",
            "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY"
        };

        // USAspending recipient categories that are (mostly) not government, used for the "exclude government" toggle.
        private static readonly string[] NonGovernmentRecipientTypes = ["category_business", "nonprofit", "higher_education"];

        // The API's recipient-type tags miss many agencies (e.g. state education departments, housing authorities),
        // so recipients whose names look governmental are also filtered out.
        private static readonly Regex GovernmentName = new(
            @"\b(department|dept|state of|commonwealth|city of|county|town of|village of|township|authority|agency|" +
            @"commission|commn|municipal|municipality|housing|board of|division of|bureau|district|government|governor|" +
            @"united nations|ministry|territory)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly TimeSpan BigFishCacheDuration = TimeSpan.FromHours(1);
        private const string GrantDataUnavailable = "Grant data isn't available right now. Please try again later.";

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IMemoryCache _cache;
        private readonly ILogger<GrantsController> _logger;

        public GrantsController(IHttpClientFactory httpClientFactory, IMemoryCache cache, ILogger<GrantsController> logger)
        {
            _httpClientFactory = httpClientFactory;
            _cache = cache;
            _logger = logger;
        }

        // GET /grants/latest?state=CA
        // Returns the 10 most recently awarded (by base obligation date) grants given to recipients located in the given state.
        [HttpGet("latest", Name = "GetLatestGrant")]
        public async Task<IActionResult> GetLatest(string state, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(state) || !StateCodes.Contains(state))
            {
                return BadRequest("state must be a two-letter US state code.");
            }

            var filters = new
            {
                award_type_codes = GrantTypeCodes,
                recipient_locations = new[] { new { country = "USA", state = state.ToUpperInvariant() } },
                time_period = new[]
                {
                    new
                    {
                        start_date = "2007-10-01", // earliest date USAspending supports
                        end_date = DateTime.UtcNow.ToString("yyyy-MM-dd")
                    }
                }
            };

            return await SearchAsync(filters, "Base Obligation Date", $"No grants found for {state.ToUpperInvariant()}.", cancellationToken);
        }

        // GET /grants/big-fish?excludeGovernment=true
        // Returns the 10 largest grants (nationwide) that were newly awarded in the last 9 months.
        // With excludeGovernment, recipients that look like government agencies are left out.
        [HttpGet("big-fish", Name = "GetBigFish")]
        public async Task<IActionResult> GetBigFish(bool excludeGovernment = false, CancellationToken cancellationToken = default)
        {
            var cacheKey = $"big-fish:{excludeGovernment}:{DateTime.UtcNow:yyyy-MM-dd}";
            if (_cache.TryGetValue(cacheKey, out List<GrantSummary>? cached) && cached is not null)
            {
                return Ok(cached);
            }

            var today = DateTime.UtcNow;
            object BuildFilters(string? recipientType = null)
            {
                var filters = new Dictionary<string, object>
                {
                    ["award_type_codes"] = GrantTypeCodes,
                    ["time_period"] = new[]
                    {
                        new
                        {
                            start_date = today.AddMonths(-9).ToString("yyyy-MM-dd"),
                            end_date = today.ToString("yyyy-MM-dd"),
                            date_type = "new_awards_only" // brand-new awards, not older grants that were just modified
                        }
                    }
                };
                if (recipientType is not null)
                {
                    filters["recipient_type_names"] = new[] { recipientType };
                }
                return filters;
            }

            try
            {
                List<GrantAward> awards;
                if (!excludeGovernment)
                {
                    var (results, error) = await FetchAsync(BuildFilters(), "Award Amount", 10, cancellationToken);
                    if (error is not null)
                    {
                        return error;
                    }
                    awards = results!;
                }
                else
                {
                    // One query per non-government recipient type, merged and re-ranked by amount.
                    var fetches = await Task.WhenAll(NonGovernmentRecipientTypes.Select(type =>
                        FetchAsync(BuildFilters(type), "Award Amount", 50, cancellationToken)));

                    var failed = fetches.FirstOrDefault(f => f.Error is not null);
                    if (failed.Error is not null)
                    {
                        return failed.Error;
                    }

                    awards = fetches
                        .SelectMany(f => f.Results!)
                        .GroupBy(a => a.GeneratedInternalId ?? Guid.NewGuid().ToString())
                        .Select(g => g.First())
                        .Where(a => !GovernmentName.IsMatch(a.RecipientName ?? ""))
                        .OrderByDescending(a => a.AwardAmount ?? 0)
                        .Take(10)
                        .ToList();
                }

                if (awards.Count == 0)
                {
                    return NotFound("No big fish found.");
                }

                var summaries = awards.Select(ToSummary).ToList();
                _cache.Set(cacheKey, summaries, BigFishCacheDuration);
                return Ok(summaries);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "USAspending request timed out");
                return StatusCode(StatusCodes.Status504GatewayTimeout, GrantDataUnavailable);
            }
        }

        // Runs an award search for grants and returns the top 10 results sorted (descending) by the given field.
        private async Task<IActionResult> SearchAsync(
            object filters, string sort, string notFoundMessage, CancellationToken cancellationToken)
        {
            try
            {
                var (results, error) = await FetchAsync(filters, sort, 10, cancellationToken);
                if (error is not null)
                {
                    return error;
                }
                if (results!.Count == 0)
                {
                    return NotFound(notFoundMessage);
                }
                return Ok(results.Select(ToSummary));
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "USAspending request timed out");
                return StatusCode(StatusCodes.Status504GatewayTimeout, GrantDataUnavailable);
            }
        }

        // Calls USAspending once (plus one retry if it fails with a server error or a network hiccup).
        private async Task<(List<GrantAward>? Results, IActionResult? Error)> FetchAsync(
            object filters, string sort, int limit, CancellationToken cancellationToken)
        {
            var body = new
            {
                filters,
                fields = Fields,
                page = 1,
                limit,
                sort,
                order = "desc"
            };

            var client = _httpClientFactory.CreateClient("usaspending");
            const int maxAttempts = 2;

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var response = await client.PostAsJsonAsync("search/spending_by_award/", body, cancellationToken);

                    if (response.IsSuccessStatusCode)
                    {
                        var result = await response.Content.ReadFromJsonAsync<AwardSearchResponse>(cancellationToken);
                        return (result?.Results ?? [], null);
                    }

                    var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                    _logger.LogWarning("USAspending returned {StatusCode} (attempt {Attempt}): {Detail}",
                        (int)response.StatusCode, attempt, detail);

                    if ((int)response.StatusCode >= 500 && attempt < maxAttempts)
                    {
                        await Task.Delay(500, cancellationToken);
                        continue;
                    }

                    return (null, StatusCode(StatusCodes.Status502BadGateway, GrantDataUnavailable));
                }
                catch (HttpRequestException ex)
                {
                    _logger.LogError(ex, "Failed to reach USAspending (attempt {Attempt})", attempt);
                    if (attempt < maxAttempts)
                    {
                        await Task.Delay(500, cancellationToken);
                        continue;
                    }
                    return (null, StatusCode(StatusCodes.Status502BadGateway, GrantDataUnavailable));
                }
            }
        }

        private static GrantSummary ToSummary(GrantAward award) => new(
            award.AwardId, award.RecipientName, award.AwardAmount, award.Description,
            award.AwardingAgency, award.AwardedDate, award.StartDate, award.EndDate,
            award.RecipientLocation?.StateCode);
    }

    public record GrantSummary(
        string? AwardId,
        string? RecipientName,
        decimal? AwardAmount,
        string? Description,
        string? AwardingAgency,
        string? AwardedDate,
        string? StartDate,
        string? EndDate,
        string? RecipientState);

    public class AwardSearchResponse
    {
        [JsonPropertyName("results")]
        public List<GrantAward> Results { get; set; } = [];
    }

    public class GrantAward
    {
        [JsonPropertyName("Award ID")]
        public string? AwardId { get; set; }

        [JsonPropertyName("Recipient Name")]
        public string? RecipientName { get; set; }

        [JsonPropertyName("Award Amount")]
        public decimal? AwardAmount { get; set; }

        [JsonPropertyName("Description")]
        public string? Description { get; set; }

        [JsonPropertyName("Awarding Agency")]
        public string? AwardingAgency { get; set; }

        [JsonPropertyName("Base Obligation Date")]
        public string? AwardedDate { get; set; }

        [JsonPropertyName("Start Date")]
        public string? StartDate { get; set; }

        [JsonPropertyName("End Date")]
        public string? EndDate { get; set; }

        [JsonPropertyName("Recipient Location")]
        public RecipientLocation? RecipientLocation { get; set; }

        [JsonPropertyName("generated_internal_id")]
        public string? GeneratedInternalId { get; set; }
    }

    public class RecipientLocation
    {
        [JsonPropertyName("state_code")]
        public string? StateCode { get; set; }
    }
}
