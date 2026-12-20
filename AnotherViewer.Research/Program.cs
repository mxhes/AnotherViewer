using System.Globalization;
using AnotherViewer.Core;
using AnotherViewer.Core.Training;

namespace AnotherViewer.Research
{
    /// <summary>
    /// Offline tools for the price history: info, export (training CSV) and backtest.
    /// Also: keygen --out file (makes the release signing key pair; prints only the public key).
    /// Usage: AnotherViewer.Research info|export|backtest|train|score [--db file] [--realm scope] [--region scope]
    ///        [--horizon hours] [--step hours] [--out file.csv] [--top n] [--test-fraction f] [--min-sold n] [--lightgbm false]
    /// Only reads the price history, but opening the database applies the same schema checks and upgrades as the viewer
    /// (HistoryStore's start-up); run it on a copy if you want to be sure nothing is touched.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0 || args[0] is "-h" or "--help")
            {
                Console.WriteLine("usage: AnotherViewer.Research keygen --out <file>   (release signing key; see README)");
                Console.WriteLine("       AnotherViewer.Research info|export|backtest|train|score [--db file] [--realm scope] [--region scope]");
                Console.WriteLine("       [--horizon 24] [--step 1] [--out training.csv] [--top 20] [--test-fraction 0.3] [--min-sold 1] [--lightgbm false]");
                return args.Length == 0 ? 1 : 0;
            }

            if (args[0] == "keygen")
                return KeyGenCommand.Run(args.Skip(1).ToArray(), Console.Out, Console.Error);

            try
            {
                var opt = ParseOptions(args.Skip(1).ToArray());
                string db = opt.GetValueOrDefault("db") ?? HistoryStore.DefaultDatabasePath;
                if (!File.Exists(db)) { Console.Error.WriteLine($"Database not found: {db}"); return 2; }
                using var store = new HistoryStore(db);

                var series = store.ListSeries();
                switch (args[0])
                {
                    case "info":
                        foreach (var (scope, field, items) in series)
                            Console.WriteLine($"{scope,-20} {field,-20} {items,7} items");
                        return 0;
                    case "export":
                    case "backtest":
                    case "train":
                    case "score":
                        return Run(args[0], store, series, opt);
                    default:
                        Console.Error.WriteLine($"Unknown command '{args[0]}'");
                        return 1;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static int Run(string command, HistoryStore store, List<(string scope, string field, long items)> series, Dictionary<string, string> opt)
        {
            string realm = opt.GetValueOrDefault("realm") ?? OnlyScopeWith(series, "minBuyout", "--realm");
            string? region = opt.GetValueOrDefault("region") ?? TryOnlyScopeWith(series, "regionMarketValue");
            var options = new TrainingOptions(
                HorizonHours: Int(opt, "horizon", 24), StepHours: Int(opt, "step", 1));

            if (command == "score")
                return Score(store, realm, region, opt);

            Console.Error.WriteLine($"Realm scope: {realm}; region scope: {region ?? "(none)"}; horizon {options.HorizonHours}h, step {options.StepHours}h");
            var examples = TrainingDataBuilder.Build(store, realm, region, options);
            int labeled = examples.Count(e => e.HasLabel);
            int anchors = examples.Select(e => e.Time).Distinct().Count();
            Console.Error.WriteLine($"{examples.Count} rows at {anchors} snapshots, {labeled} with an outcome");

            if (command == "export")
            {
                string path = opt.GetValueOrDefault("out") ?? "training.csv";
                using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
                TrainingCsv.Write(writer, examples);
                Console.WriteLine($"Wrote {examples.Count} rows to {Path.GetFullPath(path)}");
                return 0;
            }

            if (command == "train")
                return Train(examples, options, opt);

            var bt = new BacktestOptions(
                TopK: Int(opt, "top", 20),
                TestFraction: double.Parse(opt.GetValueOrDefault("test-fraction") ?? "0.3", CultureInfo.InvariantCulture),
                EmbargoHours: options.HorizonHours,
                MinSoldPerDay: double.Parse(opt.GetValueOrDefault("min-sold") ?? "1", CultureInfo.InvariantCulture));
            var strategies = RuleStrategy.Baselines().ToList();
            LightGbmStrategy? gbm = null;
            if (opt.GetValueOrDefault("lightgbm") != "false")
                strategies.Add(gbm = new LightGbmStrategy(bt));

            // Vendor prices (from the downloaded item data) let the backtest charge the deposit; without them 'after dep.' is n/a
            var meta = new CsvItemMetaProvider(opt.GetValueOrDefault("meta") ?? ItemNamesDownloader.DefaultMetaDestination);
            Func<string, long?>? vendorPrice = meta.Count > 0
                ? key => meta.TryGetMeta(key, out var m) && m.SellPrice > 0 ? m.SellPrice : null
                : null;
            Console.WriteLine(BacktestRunner.Run(examples, strategies, bt, vendorPrice).ToText());
            if (gbm != null)
            {
                if (gbm.TrainedRows == 0)
                    Console.WriteLine("lightgbm: not enough eligible training rows yet, so it scored nothing.");
                else
                {
                    Console.WriteLine($"lightgbm trained on {gbm.TrainedRows} rows. Most used features (share of total gain):");
                    foreach (var (feature, importance) in gbm.Importances.Take(8))
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {feature,-18}{importance * 100,5:0.0}%"));
                }
            }
            return 0;
        }

        /// <summary>Prints the model's best-scored items for the newest snapshot (what the viewer's Model % column shows).</summary>
        private static int Score(HistoryStore store, string realm, string? region, Dictionary<string, string> opt)
        {
            string path = opt.GetValueOrDefault("model") ?? ModelScorer.DefaultModelPath;
            var model = TreeModel.TryLoad(path, out var problem);
            if (model == null) { Console.Error.WriteLine($"Cannot use {path}: {problem}"); return 3; }

            var rows = TrainingDataBuilder.BuildLatest(store, realm, region).Where(model.Covers).ToList();
            int top = Int(opt, "top", 15);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{rows.Count} items scored for the newest snapshot; predicted return after {model.HorizonHours}h:"));
            foreach (var e in rows.Select(r => (r, p: model.Predict(r.Features))).OrderByDescending(x => x.p).Take(top))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  {e.r.ItemKey,-12}{e.p * 100,7:+0.0;-0.0}%   buyout {e.r.BuyoutCopper / 10000.0:0.00}g   deal {e.r.Feature(TrainingFeatures.DealMarket) * 100:0}%"));
            return 0;
        }

        /// <summary>Trains on every row with a known outcome and writes the model file the viewer reads.</summary>
        private static int Train(List<TrainingExample> examples, TrainingOptions options, Dictionary<string, string> opt)
        {
            var bt = new BacktestOptions(
                EmbargoHours: options.HorizonHours,
                MinSoldPerDay: double.Parse(opt.GetValueOrDefault("min-sold") ?? "1", CultureInfo.InvariantCulture));
            var labeled = examples.Where(e => e.HasLabel).ToList();
            int snapshots = labeled.Select(e => e.Time).Distinct().Count();
            double days = snapshots == 0 ? 0 : (labeled.Max(e => e.Time) - labeled.Min(e => e.Time)) / 86400.0;

            var gbm = new LightGbmStrategy(bt);
            gbm.Fit(labeled);
            var model = gbm.ExportModel(options.HorizonHours, snapshots);
            if (model == null)
            {
                Console.Error.WriteLine($"Not enough data to train: {labeled.Count(e => BacktestRunner.Eligible(e, bt))} eligible rows with an outcome (needs about 500), {snapshots} snapshots with an outcome.");
                return 3;
            }

            string path = opt.GetValueOrDefault("out") ?? ModelScorer.DefaultModelPath;
            model.Save(path);
            Console.WriteLine($"Model written to {Path.GetFullPath(path)}");
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{model.Trees.Count} trees, trained on {gbm.TrainedRows} rows from {snapshots} snapshots spanning {days:0.0} days; predicts the return after {options.HorizonHours}h."));
            foreach (var (feature, importance) in gbm.Importances.Take(5))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {feature,-18}{importance * 100,5:0.0}%"));
            if (days < 14)
                Console.WriteLine("Warning: less than two weeks of history. The scores are only a guess until the backtest shows the model beating the simple rules.");
            double sparse = TrainingDiagnostics.SparseShare(examples.Select(e => e.Time));
            if (sparse > 0.1)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"Warning: {sparse * 100:0}% of the history has snapshots more than {TrainingDiagnostics.SparseGap.TotalHours:0}h apart (thinned history). The model's features need hourly data, so those rows are mostly empty. Turn on Keep full history to collect data worth training on."));
            return 0;
        }

        private static string OnlyScopeWith(List<(string scope, string field, long items)> series, string field, string flag) =>
            TryOnlyScopeWith(series, field) ?? throw new ArgumentException(
                $"Could not pick a scope with '{field}' automatically; pass {flag} (see the 'info' command)");

        private static string? TryOnlyScopeWith(List<(string scope, string field, long items)> series, string field)
        {
            var scopes = series.Where(s => s.field == field).Select(s => s.scope).Distinct().ToList();
            return scopes.Count == 1 ? scopes[0] : null;
        }

        private static int Int(Dictionary<string, string> opt, string key, int fallback) =>
            opt.TryGetValue(key, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

        private static Dictionary<string, string> ParseOptions(string[] args)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--") || i + 1 >= args.Length)
                    throw new ArgumentException($"Unexpected argument '{args[i]}'");
                result[args[i][2..]] = args[++i];
            }
            return result;
        }
    }
}
