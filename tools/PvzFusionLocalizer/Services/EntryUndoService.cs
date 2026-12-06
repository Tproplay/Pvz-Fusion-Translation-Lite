using System.Runtime.CompilerServices;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

/// <summary>
/// Manages per-entry undo/redo history with caret preservation and 500ms edit coalescing.
/// Uses a ConditionalWeakTable so unloaded table entries are garbage-collected automatically.
/// </summary>
public sealed class EntryUndoService
{
    private sealed record UndoSnapshot(string Text, int CaretIndex, DateTime TimestampUtc);

    private sealed class UndoStack
    {
        public readonly List<UndoSnapshot> History = new();
        public int Index = -1;
    }

    private const int MaxUndoSteps = 200;
    private static readonly TimeSpan UndoMergeWindow = TimeSpan.FromMilliseconds(500);

    private readonly ConditionalWeakTable<TranslationEntry, UndoStack> _stacks = new();

    public void EnsureInitialized(TranslationEntry? entry, int caretIndex = 0)
    {
        if (entry == null) return;
        var stack = _stacks.GetOrCreateValue(entry);
        if (stack.History.Count == 0)
        {
            var text = entry.TargetText ?? string.Empty;
            stack.History.Add(new UndoSnapshot(text, Math.Clamp(caretIndex, 0, text.Length), DateTime.UtcNow));
            stack.Index = 0;
        }
    }

    public void RecordEdit(TranslationEntry? entry, string newText, int caretIndex, bool forceNewStep = false)
    {
        if (entry == null) return;
        var stack = _stacks.GetOrCreateValue(entry);
        EnsureInitialized(entry, 0);

        if (stack.Index >= 0 && stack.Index < stack.History.Count && stack.History[stack.Index].Text == newText)
        {
            return;
        }

        if (stack.Index < stack.History.Count - 1)
        {
            stack.History.RemoveRange(stack.Index + 1, stack.History.Count - 1 - stack.Index);
        }

        var now = DateTime.UtcNow;
        if (!forceNewStep
            && stack.Index > 0
            && (now - stack.History[stack.Index].TimestampUtc) <= UndoMergeWindow)
        {
            stack.History[stack.Index] = new UndoSnapshot(newText, caretIndex, now);
            return;
        }

        stack.History.Add(new UndoSnapshot(newText, caretIndex, now));
        if (stack.History.Count > MaxUndoSteps)
        {
            stack.History.RemoveAt(0);
        }
        stack.Index = stack.History.Count - 1;
    }

    public bool TryUndo(TranslationEntry? entry, out string text, out int caretIndex)
    {
        if (entry == null)
        {
            text = string.Empty;
            caretIndex = 0;
            return false;
        }

        var stack = _stacks.GetOrCreateValue(entry);
        EnsureInitialized(entry, 0);
        if (stack.Index > 0)
        {
            stack.Index--;
            var snap = stack.History[stack.Index];
            text = snap.Text;
            caretIndex = Math.Clamp(snap.CaretIndex, 0, text.Length);
            return true;
        }

        text = entry.TargetText;
        caretIndex = 0;
        return false;
    }

    public bool TryRedo(TranslationEntry? entry, out string text, out int caretIndex)
    {
        if (entry == null)
        {
            text = string.Empty;
            caretIndex = 0;
            return false;
        }

        var stack = _stacks.GetOrCreateValue(entry);
        EnsureInitialized(entry, 0);
        if (stack.Index >= 0 && stack.Index < stack.History.Count - 1)
        {
            stack.Index++;
            var snap = stack.History[stack.Index];
            text = snap.Text;
            caretIndex = Math.Clamp(snap.CaretIndex, 0, text.Length);
            return true;
        }

        text = entry.TargetText;
        caretIndex = 0;
        return false;
    }

    public void Clear(TranslationEntry? entry)
    {
        if (entry == null) return;
        if (_stacks.TryGetValue(entry, out var stack))
        {
            stack.History.Clear();
            stack.Index = -1;
        }
    }
}
