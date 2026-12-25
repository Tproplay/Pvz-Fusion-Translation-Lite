using System.ComponentModel;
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
            new PropertyMetadata(null, OnEntryChanged));

    public static readonly DependencyProperty SummaryProperty =
        DependencyProperty.Register(
            nameof(Summary),
            typeof(string),
            typeof(LengthChip),
            new PropertyMetadata(null, OnDirectPropChanged));

    public static readonly DependencyProperty StateProperty =
        DependencyProperty.Register(
            nameof(State),
            typeof(EntryLengthState?),
            typeof(LengthChip),
            new PropertyMetadata(null, OnDirectPropChanged));

    private static readonly DependencyPropertyKey EffectiveSummaryPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(EffectiveSummary),
            typeof(string),
            typeof(LengthChip),
            new PropertyMetadata(string.Empty));

    private static readonly DependencyPropertyKey EffectiveStatePropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(EffectiveState),
            typeof(EntryLengthState),
            typeof(LengthChip),
            new PropertyMetadata(EntryLengthState.Success));

    private static readonly DependencyPropertyKey EffectiveHasContentPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(EffectiveHasContent),
            typeof(bool),
            typeof(LengthChip),
            new PropertyMetadata(false));

    public static readonly DependencyProperty EffectiveSummaryProperty = EffectiveSummaryPropertyKey.DependencyProperty;
    public static readonly DependencyProperty EffectiveStateProperty = EffectiveStatePropertyKey.DependencyProperty;
    public static readonly DependencyProperty EffectiveHasContentProperty = EffectiveHasContentPropertyKey.DependencyProperty;

    public TranslationEntry? Entry
    {
        get => (TranslationEntry?)GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public string? Summary
    {
        get => (string?)GetValue(SummaryProperty);
        set => SetValue(SummaryProperty, value);
    }

    public EntryLengthState? State
    {
        get => (EntryLengthState?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public string EffectiveSummary => (string)GetValue(EffectiveSummaryProperty);
    public EntryLengthState EffectiveState => (EntryLengthState)GetValue(EffectiveStateProperty);
    public bool EffectiveHasContent => (bool)GetValue(EffectiveHasContentProperty);

    public LengthChip()
    {
        InitializeComponent();
    }

    private static void OnEntryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chip = (LengthChip)d;
        if (e.OldValue is INotifyPropertyChanged oldNpc)
        {
            oldNpc.PropertyChanged -= chip.OnEntryPropertyChanged;
        }
        if (e.NewValue is INotifyPropertyChanged newNpc)
        {
            newNpc.PropertyChanged += chip.OnEntryPropertyChanged;
        }
        chip.RefreshEffectiveValues();
    }

    private static void OnDirectPropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((LengthChip)d).RefreshEffectiveValues();
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TranslationEntry.LengthSummary) or nameof(TranslationEntry.LengthState))
        {
            RefreshEffectiveValues();
        }
    }

    private void RefreshEffectiveValues()
    {
        if (Summary != null)
        {
            SetValue(EffectiveHasContentPropertyKey, !string.IsNullOrEmpty(Summary));
            SetValue(EffectiveSummaryPropertyKey, Summary);
            SetValue(EffectiveStatePropertyKey, State ?? EntryLengthState.Success);
        }
        else if (Entry != null)
        {
            SetValue(EffectiveHasContentPropertyKey, true);
            SetValue(EffectiveSummaryPropertyKey, Entry.LengthSummary);
            SetValue(EffectiveStatePropertyKey, Entry.LengthState);
        }
        else
        {
            SetValue(EffectiveHasContentPropertyKey, false);
            SetValue(EffectiveSummaryPropertyKey, string.Empty);
            SetValue(EffectiveStatePropertyKey, EntryLengthState.Success);
        }
    }
}
