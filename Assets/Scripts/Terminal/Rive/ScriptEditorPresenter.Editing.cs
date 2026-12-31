using System;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public partial class ScriptEditorPresenter
    {
        private readonly List<string> undo = new(), redo = new();
        private string saved = "", resultText = "", errorText = "";
        private bool busy;
        private int runId, activeLine;
        private Label dirty;
        private TextField search;
        private VisualElement prompt;
        private ScrollView source;
        private bool Dirty => saved != editorInputField.value;

        private void BuildTools(VisualElement toolbar)
        {
            dirty = UiKit.Text(toolbar, "");
            var tools = UiKit.Box(editorPanel, "ui-row");
            search = UiKit.Input(tools, 128);
            UiKit.PressKey(tools, "ui.find", FindNext);
            UiKit.Press(tools, "↶", () => Recall(undo, redo));
            UiKit.Press(tools, "↷", () => Recall(redo, undo));
        }

        private async UniTask Perform(Func<UniTask> action)
        {
            if (busy) return;
            busy = true;
            editorPanel.SetEnabled(false);
            try { await action(); }
            catch (Exception ex) { if (this != null) Report(ex.Message); }
            finally
            {
                busy = false;
                if (this != null) editorPanel.SetEnabled(true);
            }
        }

        public void Saved(string file, string text)
        {
            if (currentFileName != file) return;
            saved = text;
            dirty.text = Dirty ? "*" : "";
        }

        private void Replace(string file, string text, bool fresh)
        {
            runId++;
            resultText = errorText = "";
            currentFileName = file;
            nameInput.value = file;
            saved = fresh ? null : text;
            undo.Clear();
            redo.Clear();
            SetSource(text, 0);
        }

        private bool Guard(Action next)
        {
            if (busy || prompt != null) return true;
            if (!Dirty) return false;
            if (!active) SetEditorActive(true);
            Ask(null, next);
            return true;
        }

        private void Ask(string deletion, Action next)
        {
            if (prompt != null) return;
            foreach (var sibling in editorPanel.parent.Children())
                if (sibling != editorPanel) sibling.SetEnabled(false);
            foreach (var child in editorPanel.Children()) child.SetEnabled(false);
            prompt = UiKit.Box(editorPanel, "ui-row");
            UiKit.Text(prompt, deletion ?? currentFileName);
            UiKit.PressKey(prompt, "menu.cancel", () => CancelPrompt()).Focus();
            if (deletion != null)
                UiKit.PressKey(prompt, "editor.delete", () => { CancelPrompt(); next(); });
            else
            {
                UiKit.PressKey(prompt, "ui.discard", () =>
                {
                    CancelPrompt();
                    Replace(saved == null ? "" : currentFileName, saved ?? "", false);
                    next();
                });
                UiKit.PressKey(prompt, "editor.save", () => SaveThen(next).Forget());
            }
        }

        private async UniTask SaveThen(Action next)
        {
            CancelPrompt();
            await Save();
            if (this != null && !Dirty) next();
        }

        private bool CancelPrompt()
        {
            if (prompt == null) return false;
            prompt.RemoveFromHierarchy();
            prompt = null;
            foreach (var sibling in editorPanel.parent.Children())
                if (sibling != editorPanel) sibling.SetEnabled(true);
            foreach (var child in editorPanel.Children()) child.SetEnabled(true);
            editorInputField.Focus();
            return true;
        }

        private static void Remember(List<string> history, string text)
        {
            if (history.Count >= 48) history.RemoveAt(0);
            history.Add(text ?? "");
        }

        private void Edited(ChangeEvent<string> e)
        {
            Remember(undo, e.previousValue);
            redo.Clear();
            dirty.text = Dirty ? "*" : "";
            activeLine = 0;
            NumberLines(e.newValue);
            Highlight();
        }

        private void SetSource(string text, int cursor)
        {
            editorInputField.SetValueWithoutNotify(text);
            editorInputField.SelectRange(cursor, cursor);
            dirty.text = Dirty ? "*" : "";
            activeLine = 0;
            NumberLines(text);
            Highlight();
        }

        private void Recall(List<string> from, List<string> to)
        {
            if (from.Count == 0) return;
            Remember(to, editorInputField.value);
            string text = from[^1];
            from.RemoveAt(from.Count - 1);
            editorInputField.Focus();
            SetSource(text, Mathf.Clamp(editorInputField.cursorIndex, 0, text.Length));
        }

        private string[] lines = Array.Empty<string>();

        private void DrawLines(MeshGenerationContext context)
        {
            var area = editorInputField.contentRect;
            float h = numbers.contentRect.height / Mathf.Max(1, lineCount);
            if (!(h > 0) || !(area.width > 0)) return;
            var pen = context.painter2D;
            for (int i = 0; i < lines.Length; i++)
            {
                string word = lines[i];
                bool comment = word.StartsWith("&", StringComparison.Ordinal);
                bool keyword = word is "if" or "else" or "elif" or "while" or "for" or "end" or "int" or "log" or "send" or "get" or "sense" or "wait";
                if (i + 1 != activeLine && !comment && !keyword) continue;
                float y = area.y + h * (i + 0.5f);
                pen.lineWidth = h;
                pen.strokeColor = i + 1 == activeLine ? RiveEditorPalette.ActiveLine
                    : comment ? RiveEditorPalette.CommentLine : RiveEditorPalette.KeywordLine;
                pen.BeginPath();
                pen.MoveTo(new Vector2(area.x, y));
                pen.LineTo(new Vector2(area.xMax, y));
                pen.Stroke();
            }
        }

        private void Highlight()
        {
            string text = editorInputField.value ?? "";
            int line = 1;
            for (int i = 0; i < Mathf.Min(editorInputField.cursorIndex, text.Length); i++)
                if (text[i] == '\n') line++;
            if (activeLine == line) return;
            bool rebuild = activeLine == 0;
            activeLine = line;
            // Only generated numbers receive markup. Never parse pasted text as rich text.
            var gutter = new StringBuilder();
            int number = 0;
            if (rebuild)
            {
                lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++) lines[i] = lines[i].TrimStart().Split(' ', '\t', '(')[0];
            }
            editorInputField.MarkDirtyRepaint();
            foreach (string word in lines)
            {
                if (++number > 1) gutter.Append('\n');
                string colour = number == line ? RiveEditorPalette.GutterActiveHex
                    : word.StartsWith("&") ? RiveEditorPalette.GutterCommentHex
                    : word is "if" or "elif" or "else" or "for" or "while" or "end" ? RiveEditorPalette.GutterKeywordHex
                    : RiveEditorPalette.GutterDefaultHex;
                gutter.Append("<color=").Append(colour).Append('>').Append(number == line ? "›" : " ").Append(number).Append("</color>");
            }
            numbers.text = gutter.ToString();
        }

        private void Select(int start, int end)
        {
            editorInputField.Focus();
            editorInputField.SelectRange(start, end);
            Highlight();
            float height = numbers.contentRect.height / Mathf.Max(1, lineCount);
            if (height > 0) source.scrollOffset = new Vector2(source.scrollOffset.x, Mathf.Max(0, activeLine - 3) * height);
        }

        private void FindNext()
        {
            string term = search.value;
            if (string.IsNullOrEmpty(term)) return;
            string text = editorInputField.value;
            int at = text.IndexOf(term, Mathf.Clamp(Mathf.Max(editorInputField.cursorIndex, editorInputField.selectIndex), 0, text.Length), StringComparison.OrdinalIgnoreCase);
            if (at < 0) at = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) Select(at, at + term.Length);
        }

        private void ShowOutput(string text)
        {
            SetStatusVisible(true);
            Report(text, text == errorText);
        }

        private void GoToError()
        {
            if (string.IsNullOrEmpty(errorText)) return;
            int marker = errorText.IndexOf("Line ", StringComparison.Ordinal);
            if (marker < 0) return;
            int end = errorText.IndexOf(':', marker);
            if (end < 0 || !int.TryParse(errorText.Substring(marker + 5, end - marker - 5), out int line) || line < 1) return;
            string text = editorInputField.value;
            int at = 0;
            while (--line > 0)
            {
                at = text.IndexOf('\n', at) + 1;
                if (at == 0) return;
            }
            end = text.IndexOf('\n', at);
            Select(at, end < 0 ? text.Length : end);
        }

        private void Keys(KeyDownEvent e)
        {
            if (prompt != null || busy) return;
            bool code = e.target == editorInputField || e.target is VisualElement target && editorInputField.Contains(target);
            if (e.ctrlKey || e.commandKey)
            {
                switch (e.keyCode)
                {
                    case KeyCode.S: SaveCurrentFile(); break;
                    case KeyCode.Return: case KeyCode.KeypadEnter: Run().Forget(); break;
                    case KeyCode.F: search.Focus(); search.SelectAll(); break;
                    case KeyCode.Z when code && !e.shiftKey: Recall(undo, redo); break;
                    case KeyCode.Z when code: case KeyCode.Y when code: Recall(redo, undo); break;
                    default: return;
                }
            }
            else if (code && e.keyCode == KeyCode.Tab && !e.shiftKey)
            {
                Insert("    ");
            }
            else if (code && e.keyCode == KeyCode.Return && !e.altKey)
            {
                string text = editorInputField.value;
                int cursor = Mathf.Clamp(editorInputField.cursorIndex, 0, text.Length);
                int start = cursor == 0 ? 0 : text.LastIndexOf('\n', cursor - 1) + 1;
                string prefix = text.Substring(start, cursor - start);
                string indent = RiveEditing.Indentation(prefix);
                if (indent.Length == 0 || UnityEngine.InputSystem.Keyboard.current?.imeSelected.isPressed == true) return;
                Insert("\n" + indent);
            }
            else return;
            e.StopImmediatePropagation();
        }

        private void Insert(string value)
        {
            int a = Math.Min(editorInputField.cursorIndex, editorInputField.selectIndex);
            int b = Math.Max(editorInputField.cursorIndex, editorInputField.selectIndex);
            string text = editorInputField.value;
            if (a < 0 || b > text.Length || text.Length + value.Length - (b - a) > RiveParser.MaxSourceLength) return;
            editorInputField.value = text.Remove(a, b - a).Insert(a, value);
            editorInputField.SelectRange(a + value.Length, a + value.Length);
        }
    }
}
