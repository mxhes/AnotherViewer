using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace AnotherViewer.Core.Training
{
    /// <summary>Writes training rows as CSV for Python / LightGBM / anything else. Invariant culture; unknown values are empty.</summary>
    public static class TrainingCsv
    {
        public static void Write(TextWriter writer, IEnumerable<TrainingExample> examples)
        {
            writer.WriteLine("time,item_key,buyout_copper," + string.Join(",", TrainingFeatures.Names) + ",net_return");
            foreach (var e in examples)
            {
                writer.Write(e.Time.ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(Escape(e.ItemKey));
                writer.Write(',');
                writer.Write(e.BuyoutCopper.ToString(CultureInfo.InvariantCulture));
                foreach (var v in e.Features)
                {
                    writer.Write(',');
                    if (!double.IsNaN(v)) writer.Write(v.ToString("R", CultureInfo.InvariantCulture));
                }
                writer.Write(',');
                if (e.NetReturn.HasValue) writer.Write(e.NetReturn.Value.ToString("R", CultureInfo.InvariantCulture));
                writer.WriteLine();
            }
        }

        private static string Escape(string s) =>
            s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
