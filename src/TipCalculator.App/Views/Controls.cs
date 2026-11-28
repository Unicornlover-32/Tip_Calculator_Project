using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace TipCalculator.App.Views;

/// <summary>A numbered step heading, e.g. "② Count the cash".</summary>
public sealed class StepHeader : StackPanel
{
    public static readonly DependencyProperty NumberProperty =
        DependencyProperty.Register(nameof(Number), typeof(string), typeof(StepHeader), new PropertyMetadata(""));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(StepHeader), new PropertyMetadata(""));

    public StepHeader()
    {
        Orientation = Orientation.Horizontal;
        var badgeText = new TextBlock
        {
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        badgeText.SetBinding(TextBlock.TextProperty, new Binding(nameof(Number)) { Source = this });
        var badge = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = badgeText,
        };
        badge.SetResourceReference(Border.BackgroundProperty, "PrimaryBrush");

        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(StyleProperty, "CardTitle");
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Title)) { Source = this });

        Children.Add(badge);
        Children.Add(title);
    }

    public string Number
    {
        get => (string)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }
}

/// <summary>The column layout shared by every row of the payout table, so header, rows and totals line up.</summary>
public sealed class PayoutColumnsGrid : Grid
{
    public PayoutColumnsGrid()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });                                      // 0 paid tick
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star), MinWidth = 130 });  // 1 person
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star), MinWidth = 150 });  // 2 made up of
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });                                      // 3 payout
        for (int i = 0; i < 6; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });                                  // 4-9 €50 … €1
        }

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });                                      // 10 pieces
    }
}
