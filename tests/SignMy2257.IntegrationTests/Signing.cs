using System.Net;
using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests;

/// <summary>The performer's two steps: enter the details, then review and sign them.</summary>
internal static class Signing
{
    public static async Task<string> VersionAsync(Browser browser, string link) =>
        Regex.Match(await (await browser.GetAsync($"{link}/review")).Content.ReadAsStringAsync(),
            "name=\"Input.Reviewed\" value=\"([^\"]+)\"").Groups[1].Value;

    /// <summary>
    /// Enters the details and signs them. Returns the first step's response when the details are refused.
    /// A "Input.Reviewed" field, if given, replaces what the review page held.
    /// </summary>
    public static async Task<HttpResponseMessage> SubmitAsync(Browser browser, string link, Dictionary<string, string> fields)
    {
        var entered = await browser.SubmitAsync($"{link}/details", "performer", fields);
        if (entered.StatusCode != HttpStatusCode.Found)
        {
            return entered;
        }

        var signing = new Dictionary<string, string>(fields);
        signing.TryAdd("Input.Reviewed", await VersionAsync(browser, link));
        return await browser.SubmitAsync($"{link}/review", "sign", signing);
    }
}
