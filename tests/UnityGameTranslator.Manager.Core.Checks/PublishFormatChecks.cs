using System.Net;
using System.Text;
using UnityGameTranslator.Manager.Core.Api;

namespace UnityGameTranslator.Manager.Core.Checks;

/// <summary>
/// A translation in a format the server cannot keep is not sent (user, 2026-11-15; common/spec/translation-file/format.md): the server says what it keeps in the
/// answer of check-uuid (`format`), a server that says nothing keeps the format 1, and the wall is the socle's, said before the file leaves.
/// </summary>
internal static class PublishFormatChecks
{
    private sealed class Answer(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private static LineageStanding? Asked(string body) =>
        new TranslationPublisher(new HttpClient(new Answer(body))).CheckAsync("0b9a8c1e-0000-4000-8000-000000000001", "token").GetAwaiter().GetResult();

    public static void Wall()
    {
        Program.Section("A translation in a format the server cannot keep is not sent");
        var silent = Asked("""{"exists":false}""");
        var keeps2 = Asked("""{"exists":false,"format":2}""");
        var mine = Asked("""{"exists":true,"role":"main","format":2,"translation":{"id":7,"file_hash":"h"}}""");
        var theirs = Asked("""{"exists":true,"role":"none","format":1,"main":{"uploader":"someone"}}""");
        Program.Check(silent!.KeepsFormat is null && keeps2!.KeepsFormat == 2 && mine!.KeepsFormat == 2 && theirs!.KeepsFormat == 1,
            "the format the server keeps is read from check-uuid, on a new lineage, on one of ours and on somebody else's; absent stays absent", $"{silent.KeepsFormat} {keeps2.KeepsFormat} {mine.KeepsFormat} {theirs.KeepsFormat}");
        Program.Check(silent.FormatWall(2) is { } wall && wall.StartsWith("This server keeps format 1 only", StringComparison.Ordinal) && silent.FormatWall(1) is null,
            "a server that says nothing keeps the format 1: a format 2 file meets the wall, a format 1 file does not", silent.FormatWall(2) ?? "");
        Program.Check(keeps2.FormatWall(2) is null && mine.FormatWall(2) is null, "a server that keeps 2 lets a format 2 file go", "");
        Program.Check(theirs.FormatWall(2) is null || theirs.Act != UnityGameTranslator.Common.UploadAct.Upload,
            "an act this tool does not take is not weighed here (the wall of the format only closes a SEND)", theirs.FormatWall(2) ?? "(none)");
    }
}
