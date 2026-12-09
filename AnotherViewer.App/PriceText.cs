using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using AnotherViewer.Core;

namespace AnotherViewer.App
{
    /// <summary>
    /// Shows a copper amount as gold, silver and copper in their own colours. The text is the same as
    /// <see cref="PriceFormatter.Format"/>; the brushes are looked up through resources so a theme change restyles it live.
    /// </summary>
    public class PriceText : TextBlock
    {
        public static readonly DependencyProperty AmountProperty = DependencyProperty.Register(
            nameof(Amount), typeof(object), typeof(PriceText), new PropertyMetadata(null, (d, _) => ((PriceText)d).Rebuild()));

        public object? Amount
        {
            get => GetValue(AmountProperty);
            set => SetValue(AmountProperty, value);
        }

        private void Rebuild()
        {
            Inlines.Clear();
            long? copper = Amount switch { long l => l, int i => i, _ => null };   // anything else renders as an empty cell
            if (copper == null)
                return;

            var p = PriceFormatter.Parts(copper.Value);
            if (p.Negative)
                Inlines.Add(Coin("-", "DownBrush"));
            bool started = false;
            if (p.Gold > 0) { Inlines.Add(Coin($"{p.Gold}g", "GoldBrush")); started = true; }
            if (started || p.Silver > 0) { Inlines.Add(Coin((started ? " " : string.Empty) + $"{p.Silver}s", "SilverBrush")); started = true; }
            Inlines.Add(Coin((started ? " " : string.Empty) + $"{p.Copper}c", "CopperBrush"));
        }

        private static Run Coin(string text, string brushKey)
        {
            var run = new Run(text);
            run.SetResourceReference(TextElement.ForegroundProperty, brushKey);
            return run;
        }
    }
}
