namespace SeasonsOfLights.Api.Shop;

public sealed record SupportTicket(int Id, string Text);

/// <summary>A day's worth of support tickets for the summarize-tickets job.</summary>
public static class SampleTickets
{
    public static readonly IReadOnlyList<SupportTicket> Today =
    [
        new(301, "My order 1042 says shipped but the tracking hasn't updated in three days. I need these lights up before my party on the 20th."),
        new(302, "The warm-white strands I bought look much more yellow than the photos on your site. Can I exchange them for cool white?"),
        new(303, "Just wanted to say the solar path lights are fantastic. They lasted all night even after a cloudy day!"),
        new(304, "Half of one LED strand went dark after a week. I still have the receipt. What do I do?"),
        new(305, "I was charged twice for order 1043. Please refund the duplicate charge."),
        new(306, "Do you sell replacement bulbs for the vintage C9 strands? I can't find them on the site."),
        new(307, "The timer you recommended turns the lights on at dusk but never turns them off. Very frustrating."),
        new(308, "Will you restock the beeswax candles before the holidays? I'd like to order four boxes."),
    ];
}
