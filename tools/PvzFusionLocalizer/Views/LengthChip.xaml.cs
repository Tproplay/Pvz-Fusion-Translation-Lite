using System.Windows;
using System.Windows.Controls;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Views;

public partial class LengthChip : UserControl
{
    public static readonly DependencyProperty EntryProperty =
        DependencyProperty.Register(
            nameof(Entry),
            typeof(TranslationEntry),
            typeof(LengthChip),
            new PropertyMetadata(null));

    public TranslationEntry? Entry
    {
        get => (TranslationEntry?)GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public LengthChip()
    {
        InitializeComponent();
    }
}
