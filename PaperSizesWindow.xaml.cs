using System.Windows;
using ReturnLabelPrinter.Core;

namespace ReturnLabelPrinter;

public sealed record PaperRow(PaperInfo Paper, string Badge);

public partial class PaperSizesWindow : Window
{
    public PaperInfo? Selected { get; private set; }

    public PaperSizesWindow(PrinterInfo info, PaperInfo? current)
    {
        InitializeComponent();
        HeaderText.Text = info.Name;
        SubText.Text = $"{info.Papers.Count} paper sizes reported by the driver · prints at {info.Dpi} DPI. " +
                       "Sizes are shown portrait (short side first).";
        var rows = info.Papers.Select(p => new PaperRow(p,
            p == current ? "In use" : p == info.BestMatch ? "Best 4 × 6 match" : "")).ToList();
        List.ItemsSource = rows;
        List.SelectedItem = rows.FirstOrDefault(r => r.Paper == current) ?? rows.FirstOrDefault(r => r.Paper == info.BestMatch);
        if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
        UseButton.Click += (_, _) => Use();
        List.MouseDoubleClick += (_, _) => Use();
    }

    void Use()
    {
        if (List.SelectedItem is not PaperRow r) return;
        Selected = r.Paper;
        DialogResult = true;
    }
}
