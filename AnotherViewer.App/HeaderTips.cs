using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AnotherViewer.Core;

namespace AnotherViewer.App
{
    /// <summary>Gives every column header of a grid its tooltip from <see cref="ColumnHelp"/> (keeps the column's own header style).</summary>
    public static class HeaderTips
    {
        public static void Apply(DataGrid grid, string gridKey)
        {
            var defaultStyle = grid.TryFindResource(typeof(DataGridColumnHeader)) as Style;
            foreach (var column in grid.Columns)
            {
                var tip = ColumnHelp.Get(gridKey, column.Header as string);
                if (tip == null)
                    continue;
                var style = new Style(typeof(DataGridColumnHeader), column.HeaderStyle ?? defaultStyle);
                style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, tip));
                column.HeaderStyle = style;
            }
        }
    }
}
