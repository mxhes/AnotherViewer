using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class ItemNamesDownloaderTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_names_" + Guid.NewGuid().ToString("N"));
        public ItemNamesDownloaderTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public HttpRequestMessage? LastRequest { get; private set; }
            public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) { _respond = respond; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                LastRequest = request;
                return Task.FromResult(_respond(request));
            }
        }

        private static HttpResponseMessage Csv(string body, string mediaType = "text/csv") =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

        private const string Table =
            "ID,AllowableRace,Description_lang,Display3_lang,Display2_lang,Display1_lang,Display_lang,Flags\n" +
            "15510,-1,,,,,Grunt's Belt,0\n" +
            "17,0,\"Line one\nline two, with comma\",,,,\"Sword, \"\"Mk II\"\"\",0\r\n" +
            "15510,-1,,,,,Duplicate Ignored,0\n" +
            "99,0,,,,,,0\n" +                      // empty name -> skipped
            "abc,0,,,,,Not An Id,0\n";             // non numeric id -> skipped

        // ---- URL / build ----

        [Fact]
        public void BuildUri_UsesBuildQuery_OnlyForValidVersions()
        {
            Assert.Equal("https://wago.tools/db2/ItemSparse/csv", ItemNamesDownloader.BuildUri(null).ToString());
            Assert.Equal("https://wago.tools/db2/ItemSparse/csv?build=1.60.1.71346",
                ItemNamesDownloader.BuildUri("1.60.1.71346").ToString());
            Assert.Throws<ArgumentException>(() => ItemNamesDownloader.BuildUri("1.2.3&evil=1"));
            Assert.Throws<ArgumentException>(() => ItemNamesDownloader.BuildUri("latest"));
        }

        private string MakeInstall(string flavour, string buildInfo)
        {
            var root = Path.Combine(_dir, "WoW");
            var appHelper = Path.Combine(root, flavour, "Interface", "AddOns", "TradeSkillMaster_AppHelper");
            Directory.CreateDirectory(appHelper);
            File.WriteAllText(Path.Combine(appHelper, "AppData.lua"), "");
            if (buildInfo != null)
                File.WriteAllText(Path.Combine(root, ".build.info"), buildInfo);
            return Path.Combine(appHelper, "AppData.lua");
        }

        private const string Header = "Branch!STRING:0|Active!DEC:1|Build Key!HEX:16|Version!STRING:0|Product!STRING:0";

        [Fact]
        public void ResolveBuildVersion_PicksTheRowForTheFlavour()
        {
            var path = MakeInstall("_forever_",
                Header + "\neu|1|aa|12.1.7.71368|wow\neu|1|bb|1.60.1.71346|wowf\n");
            Assert.Equal("1.60.1.71346", ItemNamesDownloader.ResolveBuildVersion(path));
        }

        [Fact]
        public void ResolveBuildVersion_SingleRow_IsUsedEvenForUnknownFlavour()
        {
            var path = MakeInstall("_somethingnew_", Header + "\neu|1|aa|2.3.4.56789|wowx\n");
            Assert.Equal("2.3.4.56789", ItemNamesDownloader.ResolveBuildVersion(path));
        }

        [Fact]
        public void ResolveBuildVersion_AmbiguousMissingOrMalformed_ReturnsNull()
        {
            var ambiguous = MakeInstall("_somethingnew_", Header + "\neu|1|aa|1.2.3.4|wow\neu|1|bb|5.6.7.8|wowf\n");
            Assert.Null(ItemNamesDownloader.ResolveBuildVersion(ambiguous));

            Directory.Delete(Path.Combine(_dir, "WoW"), true);
            Assert.Null(ItemNamesDownloader.ResolveBuildVersion(MakeInstall("_retail_", null!)));   // no .build.info

            Directory.Delete(Path.Combine(_dir, "WoW"), true);
            Assert.Null(ItemNamesDownloader.ResolveBuildVersion(MakeInstall("_retail_", Header + "\neu|1|aa|not-a-version|wow\n")));
            Assert.Null(ItemNamesDownloader.ResolveBuildVersion(null));
        }

        // ---- conversion ----

        [Fact]
        public void Convert_KeepsIdAndName_HandlesMultilineQuotesDuplicatesAndBadRows()
        {
            using var output = new StringWriter();
            int n = ItemNamesDownloader.ConvertToCompactCsv(new StringReader(Table), output);

            Assert.Equal(2, n);
            Assert.Equal("id,name\n15510,Grunt's Belt\n17,\"Sword, \"\"Mk II\"\"\"\n", output.ToString());

            // and the app's own reader understands what we wrote
            var path = Path.Combine(_dir, "names.csv");
            File.WriteAllText(path, output.ToString());
            var provider = new CsvItemNameProvider(path);
            Assert.True(provider.TryGetName("17", out var name));
            Assert.Equal("Sword, \"Mk II\"", name);
        }

        [Fact]
        public void Convert_UnexpectedFormat_Throws()
        {
            Assert.Throws<InvalidDataException>(() =>
                ItemNamesDownloader.ConvertToCompactCsv(new StringReader("<html><body>Blocked</body></html>"), new StringWriter()));
            Assert.Throws<InvalidDataException>(() =>
                ItemNamesDownloader.ConvertToCompactCsv(new StringReader(""), new StringWriter()));
        }

        // ---- metadata ----

        private const string SparseWithMeta =
            "ID,OverallQualityID,SellPrice,ItemLevel,Display_lang\n" +
            "15510,4,999,25,Grunt's Belt\n" +
            "17,1,0,3,Plain Sword\n" +
            "17,5,5,9,Duplicate Ignored\n" +
            "abc,1,1,1,Not An Id\n";

        private const string ItemTable =
            "ID,ClassID,SubclassID,Material\n" +
            "15510,2,7,1\n" +
            "18,4,1,1\n";

        [Fact]
        public void ReadClassTable_ParsesRows()
        {
            var table = ItemNamesDownloader.ReadClassTable(new StringReader(ItemTable));
            Assert.Equal(2, table.Count);
            Assert.Equal((2, 7), table[15510]);
            Assert.Equal((4, 1), table[18]);
        }

        [Fact]
        public void ReadClassTable_MissingClassColumn_Throws()
        {
            Assert.Throws<InvalidDataException>(() =>
                ItemNamesDownloader.ReadClassTable(new StringReader("ID,Foo\n1,2\n")));
        }

        [Fact]
        public void ConvertToMetaCsv_WritesQualityClassSubclassSellPriceItemLevel()
        {
            var classes = ItemNamesDownloader.ReadClassTable(new StringReader(ItemTable));
            using var output = new StringWriter();
            int n = ItemNamesDownloader.ConvertToMetaCsv(new StringReader(SparseWithMeta), classes, output);

            Assert.Equal(2, n);
            Assert.Equal("id,quality,class,subclass,sellprice,itemlevel\n15510,4,2,7,999,25\n17,1,-1,-1,0,3\n", output.ToString());
        }

        [Fact]
        public void ConvertToMetaCsv_MissingSellPriceColumn_WritesZero()
        {
            using var output = new StringWriter();
            int n = ItemNamesDownloader.ConvertToMetaCsv(new StringReader("ID,OverallQualityID\n5,3\n"),
                new System.Collections.Generic.Dictionary<int, (int, int)>(), output);
            Assert.Equal(1, n);
            Assert.Equal("id,quality,class,subclass,sellprice,itemlevel\n5,3,-1,-1,0,0\n", output.ToString());
        }

        [Fact]
        public async Task Download_WritesBothFiles()
        {
            var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath.Contains("/Item/") ? Csv(ItemTable) : Csv(SparseWithMeta));
            var dest = Path.Combine(_dir, "out", "item_names.csv");

            var result = await new ItemNamesDownloader(new HttpClient(handler)).DownloadAsync("1.60.1.71346", dest);

            Assert.Equal(2, result.NameCount);
            Assert.Equal(2, result.MetaCount);
            var metaPath = Path.Combine(_dir, "out", "item_meta.csv");
            Assert.Equal(metaPath, result.MetaPath);
            Assert.Equal("id,quality,class,subclass,sellprice,itemlevel\n15510,4,2,7,999,25\n17,1,-1,-1,0,3\n", File.ReadAllText(metaPath));
            Assert.StartsWith("id,name\n15510,Grunt's Belt", File.ReadAllText(dest));
            Assert.False(File.Exists(metaPath + ".tmp"));
        }

        [Fact]
        public async Task Download_MetaFailure_StillSavesNames()
        {
            var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath.Contains("/Item/")
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : Csv(SparseWithMeta));
            var dest = Path.Combine(_dir, "item_names.csv");

            var result = await new ItemNamesDownloader(new HttpClient(handler)).DownloadAsync(null, dest);

            Assert.Equal(2, result.NameCount);
            Assert.Equal(0, result.MetaCount);
            Assert.True(File.Exists(dest));
            Assert.False(File.Exists(Path.Combine(_dir, "item_meta.csv")));
        }

        // ---- download ----

        [Fact]
        public async Task Download_WritesCompactCsv_RequestsTheBuild_AndReportsResult()
        {
            var handler = new FakeHandler(_ => Csv(Table));
            var dest = Path.Combine(_dir, "out", "item_names.csv");

            var result = await new ItemNamesDownloader(new HttpClient(handler))
                .DownloadAsync("1.60.1.71346", dest);

            Assert.Equal(2, result.NameCount);
            Assert.Equal("1.60.1.71346", result.BuildVersion);
            Assert.Equal("https://wago.tools/db2/ItemSparse/csv?build=1.60.1.71346", handler.LastRequest!.RequestUri!.ToString());
            Assert.Null(handler.LastRequest.Headers.Authorization);
            Assert.StartsWith("id,name\n15510,Grunt's Belt", File.ReadAllText(dest));
            Assert.False(File.Exists(dest + ".tmp"));
        }

        [Fact]
        public async Task Download_Failures_LeaveExistingFileUntouched()
        {
            var dest = Path.Combine(_dir, "item_names.csv");
            File.WriteAllText(dest, "id,name\n1,Keep Me\n");
            var original = File.ReadAllText(dest);

            await Assert.ThrowsAsync<InvalidDataException>(() => new ItemNamesDownloader(new HttpClient(
                new FakeHandler(_ => Csv("<html>Just a moment...</html>", "text/html")))).DownloadAsync(null, dest));

            await Assert.ThrowsAsync<InvalidDataException>(() => new ItemNamesDownloader(new HttpClient(
                new FakeHandler(_ => Csv("Foo,Bar\n1,2\n")))).DownloadAsync(null, dest));      // wrong columns

            await Assert.ThrowsAsync<HttpRequestException>(() => new ItemNamesDownloader(new HttpClient(
                new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)))).DownloadAsync(null, dest));

            Assert.Equal(original, File.ReadAllText(dest));
            Assert.False(File.Exists(dest + ".tmp"));
        }

        [Fact]
        public async Task Download_Cancelled_ThrowsAndWritesNothing()
        {
            var dest = Path.Combine(_dir, "item_names.csv");
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new ItemNamesDownloader(new HttpClient(new FakeHandler(_ => Csv(Table)))).DownloadAsync(null, dest, null, cts.Token));
            Assert.False(File.Exists(dest));
        }
    }
}
