using System.Windows;
using System.Windows.Controls;

namespace Urna.Admin.Infrastructure;

/// <summary>
/// Painel responsivo: coloca os filhos em colunas de mesma largura. O número de colunas depende da
/// largura disponível (cada coluna tem pelo menos <see cref="MinItemWidth"/>). Em janela estreita vira uma coluna só.
/// </summary>
public sealed class ResponsiveGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(ResponsiveGrid),
        new FrameworkPropertyMetadata(260.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(ResponsiveGrid),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RowGapProperty = DependencyProperty.Register(
        nameof(RowGap), typeof(double), typeof(ResponsiveGrid),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
        nameof(MaxColumns), typeof(int), typeof(ResponsiveGrid),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public double RowGap { get => (double)GetValue(RowGapProperty); set => SetValue(RowGapProperty, value); }

    /// <summary>0 = sem limite.</summary>
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private int ColumnsFor(double width, int count)
    {
        if (count == 0)
            return 1;

        int columns = double.IsInfinity(width)
            ? count
            : (int)Math.Floor((width + Gap) / (Math.Max(1, MinItemWidth) + Gap));

        columns = Math.Max(1, Math.Min(columns, count));
        if (MaxColumns > 0)
            columns = Math.Min(columns, MaxColumns);
        return columns;
    }

    private double ItemWidthFor(double width, int columns) =>
        double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width - Gap * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        int columns = ColumnsFor(availableSize.Width, children.Count);
        double itemWidth = ItemWidthFor(availableSize.Width, columns);

        double totalHeight = 0;
        for (int start = 0; start < children.Count; start += columns)
        {
            double rowHeight = 0;
            for (int i = start; i < Math.Min(start + columns, children.Count); i++)
            {
                children[i].Measure(new Size(itemWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, children[i].DesiredSize.Height);
            }

            totalHeight += rowHeight + (start > 0 ? RowGap : 0);
        }

        double width = double.IsInfinity(availableSize.Width) ? itemWidth * columns + Gap * (columns - 1) : availableSize.Width;
        return new Size(width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        int columns = ColumnsFor(finalSize.Width, children.Count);
        double itemWidth = ItemWidthFor(finalSize.Width, columns);

        double y = 0;
        for (int start = 0; start < children.Count; start += columns)
        {
            double rowHeight = 0;
            for (int i = start; i < Math.Min(start + columns, children.Count); i++)
                rowHeight = Math.Max(rowHeight, children[i].DesiredSize.Height);

            for (int i = start; i < Math.Min(start + columns, children.Count); i++)
            {
                double x = (i - start) * (itemWidth + Gap);
                children[i].Arrange(new Rect(x, y, itemWidth, rowHeight));
            }

            y += rowHeight + RowGap;
        }

        return finalSize;
    }
}
