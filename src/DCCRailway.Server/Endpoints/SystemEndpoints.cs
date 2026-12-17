using System.Globalization;
using System.Text.Json;
using DCCRailway.Service.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>Routes about the server itself rather than the layout's config: the recent events.</summary>
public static class SystemEndpoints {
    /// <summary>The number of events a history reply carries when no <c>limit</c> is given.</summary>
    public const int DefaultHistoryLimit = 500;

    public static void Map(IEndpointRouteBuilder api) {
        api.MapGet("/api/events/history", History).Produces<EventHistoryReply>().ProducesErrors(StatusCodes.Status400BadRequest);
    }

    /// <summary>
    /// <c>?since=n</c>: the events numbered after n (the first <c>limit</c>); none: the latest <c>limit</c>. Events the API does
    /// not carry are left out (their numbers are skipped). Reads only the sequence's own history: no railway lock.
    /// </summary>
    private static IResult History(HttpRequest request, EventSequence sequence) {
        long? since = null;
        if (request.Query.TryGetValue("since", out var sinceText)) {
            if (!long.TryParse(sinceText, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) {
                return ApiResults.Problem(StatusCodes.Status400BadRequest, "since must be 0 or more");
            }
            since = n;
        }
        var limit = DefaultHistoryLimit;
        if (request.Query.TryGetValue("limit", out var limitText)
            && (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > EventSequence.HistoryCapacity)) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, $"limit must be 1 to {EventSequence.HistoryCapacity}");
        }

        var (latest, oldest, missed, events) = sequence.History(since, limit);
        var messages = new List<JsonElement>(events.Count);
        foreach (var (seq, e) in events) {
            string json;
            try {
                json = ApiJson.Event(e, seq);
            } catch (ArgumentException) {
                continue; // an event the API does not carry
            }
            using var doc = JsonDocument.Parse(json);
            messages.Add(doc.RootElement.Clone());
        }
        return ApiResults.Json(StatusCodes.Status200OK, new EventHistoryReply(latest, oldest, missed, messages));
    }
}
