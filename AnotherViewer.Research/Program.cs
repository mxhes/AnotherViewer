using System.Globalization;
using AnotherViewer.Core;
using AnotherViewer.Core.Training;

namespace AnotherViewer.Research
{
    /// <summary>
    /// Offline tools for the price history: info, export (training CSV) and backtest.
    /// Usage: AnotherViewer.Research info|export|backtest [--db file] [--realm scope] [--region scope]
    ///        [--horizon hours] [--step hours] [--out file.csv] [--top n] [--test-fraction f] [--min-sold n] [--lightgbm false]
    /// Reads the database only; run it on a copy if you want to be sure nothing is touched.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0 || args[0] is "-h" or "--help")
            {
                Console.WriteLine("usage: AnotherViewer.Research info|export|backtest [--db file] [--realm scope] [--region scope]");
                Console.WriteLine("       [--horizon 24] [--step 1] [--out training.csv] [--top 20] [--test-fraction 0.3] [--min-sold 1] [--lightgbm false]");
                return args.Length == 0 ? 1 : 0;
            }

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

            var bt = new BacktestOptions(
                TopK: Int(opt, "top", 20),
                TestFraction: double.Parse(opt.GetValueOrDefault("test-fraction") ?? "0.3", CultureInfo.InvariantCulture),
                EmbargoHours: options.HorizonHours,
                MinSoldPerDay: double.Parse(opt.GetValueOrDefault("min-sold") ?? "1", CultureInfo.InvariantCulture));
            var strategies = RuleStrategy.Baselines().ToList();
            LightGbmStrategy? gbm = null;
            if (opt.GetValueOrDefault("lightgbm") != "false")
                strategies.Add(gbm = new LightGbmStrategy(bt));

            Console.WriteLine(BacktestRunner.Run(examples, strategies, bt).ToText());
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
