using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core.Crafting;

namespace AnotherViewer.Tests
{
    public class RecipesDownloaderTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-recipes-" + Guid.NewGuid().ToString("N"));
        public RecipesDownloaderTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private string Dest => Path.Combine(_dir, "recipes.csv");

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<string, HttpResponseMessage> _respond;
            public List<string> Requested { get; } = new();
            public FakeHandler(Func<string, HttpResponseMessage> respond) { _respond = respond; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Requested.Add(request.RequestUri!.ToString());
                var table = request.RequestUri.Segments[^2].TrimEnd('/');
                return Task.FromResult(_respond(table));
            }
        }

        private static HttpResponseMessage Csv(string body, string mediaType = "text/csv") =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

        private static HttpResponseMessage Table(string name) => Csv(name switch
        {
            "SpellEffect" => "ID,DifficultyID,EffectIndex,Effect,EffectItemType,EffectBasePointsF,SpellID\n1,0,0,24,2840,1,100\n",
            "SpellReagents" => "ID,SpellID,Reagent_0,ReagentCount_0\n1,100,2770,2\n",
            "SkillLineAbility" => "ID,SkillLine,Spell\n1,164,100\n",
            "SkillLine" => "DisplayName_lang,ID,CategoryID\nBlacksmithing,164,11\n",
            "SpellName" => "ID,Name_lang\n100,Smelt Copper\n",
            "SpellCooldowns" => "DifficultyID,CategoryRecoveryTime,RecoveryTime,StartRecoveryTime,AuraSpellID,SpellID\n0,0,345600000,1500,0,100\n",
            _ => ""
        });

        [Fact]
        public void Endpoint_UsesTheTableNameAndBuild()
        {
            Assert.Equal("https://wago.tools/db2/SpellEffect/csv", RecipesDownloader.Endpoint("SpellEffect", null).ToString());
            Assert.Equal("https://wago.tools/db2/SpellEffect/csv?build=1.60.1.71346", RecipesDownloader.Endpoint("SpellEffect", "1.60.1.71346").ToString());
        }

        [Fact]
        public async Task Download_FetchesAllSixTables_AndWritesTheRecipeFile()
        {
            var handler = new FakeHandler(Table);
            var result = await new RecipesDownloader(new HttpClient(handler)).DownloadAsync("1.60.1.71346", Dest);

            Assert.Equal(1, result.RecipeCount);
            Assert.Equal(Dest, result.Path);
            Assert.Equal(6, handler.Requested.Count);
            Assert.All(handler.Requested, u => Assert.Contains("build=1.60.1.71346", u));
            var recipes = RecipeCsv.Read(new StringReader(File.ReadAllText(Dest)));
            Assert.Equal("Smelt Copper", recipes.Single().Name);
            Assert.Equal(345600, recipes.Single().CooldownSeconds);
            Assert.False(File.Exists(Dest + ".tmp"));
        }

        [Fact]
        public async Task Download_HtmlResponse_Throws_AndKeepsTheOldFile()
        {
            File.WriteAllText(Dest, "old");
            var handler = new FakeHandler(t => t == "SpellName" ? Csv("<html></html>", "text/html") : Table(t));

            await Assert.ThrowsAsync<InvalidDataException>(() => new RecipesDownloader(new HttpClient(handler)).DownloadAsync(null, Dest));

            Assert.Equal("old", File.ReadAllText(Dest));
            Assert.False(File.Exists(Dest + ".tmp"));
        }

        [Fact]
        public async Task Download_NoRecipesFound_Throws_AndKeepsTheOldFile()
        {
            File.WriteAllText(Dest, "old");
            var handler = new FakeHandler(t => t == "SpellReagents" ? Csv("ID,SpellID,Reagent_0,ReagentCount_0\n") : Table(t));

            await Assert.ThrowsAsync<InvalidDataException>(() => new RecipesDownloader(new HttpClient(handler)).DownloadAsync(null, Dest));

            Assert.Equal("old", File.ReadAllText(Dest));
            Assert.False(File.Exists(Dest + ".tmp"));
        }

        [Fact]
        public async Task Download_ServerError_Throws_AndWritesNothing()
        {
            var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
            await Assert.ThrowsAsync<HttpRequestException>(() => new RecipesDownloader(new HttpClient(handler)).DownloadAsync(null, Dest));
            Assert.False(File.Exists(Dest));
        }

        [Fact]
        public void DefaultDestination_IsNextToTheItemNames() =>
            Assert.Equal(Path.GetDirectoryName(AnotherViewer.Core.ItemNamesDownloader.DefaultDestination), Path.GetDirectoryName(RecipesDownloader.DefaultDestination));
    }
}
