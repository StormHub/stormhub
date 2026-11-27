using System.ComponentModel;

namespace App.Agents;

/// <summary>
/// What skill_worker returns: the facts it found, as JSON. The main agent writes the answer to the user from these.
/// </summary>
[Description("Facts found for the request. Contains only data returned by the endpoints, never guesses.")]
internal sealed record WorkerResult(
    [property: Description("Products relevant to the request, in the order the catalog returned them. Empty if none matched.")]
    IReadOnlyList<WorkerProduct> Products,
    [property: Description(
        "found: products match the request as asked. " +
        "no_match: nothing matched, even after broadening. " +
        "broadened: nothing matched as asked, so products come from a broader search (for example the category instead of a brand). " +
        "error: an endpoint failed; see error.")]
    WorkerOutcome Outcome,
    [property: Description("What failed (endpoint, status and message) when outcome is error; otherwise null.")]
    string? Error);

/// <summary>How the request went. Serialized in snake_case: found, no_match, broadened, error.</summary>
internal enum WorkerOutcome
{
    Found,
    NoMatch,
    Broadened,
    Error,
}

[Description("One product. Fields not looked up for this request are null.")]
internal sealed record WorkerProduct(
    [property: Description("Exact product id, for example p_laptop_dell. Always set.")]
    string Id,
    [property: Description("Product name.")]
    string Name,
    [property: Description("Product category, for example laptop.")]
    string? Category,
    [property: Description("List price before any deal.")]
    decimal? ListPrice,
    [property: Description("Active discount in percent; 0 when there is no deal; null if pricing was not looked up.")]
    int? DiscountPct,
    [property: Description("Name of the active promotion, or null.")]
    string? Promo,
    [property: Description("Price after the discount; null if pricing was not looked up.")]
    decimal? FinalPrice);
