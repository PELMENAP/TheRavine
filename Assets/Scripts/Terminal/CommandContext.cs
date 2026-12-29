using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.UIElements;
using UnityEngine;

using TheRavine.Generator;
using TheRavine.EntityControl;

namespace TheRavine.Base
{
    public class CommandContext : IDisposable
    {
        private struct Entry
        {
            public string Text;
            public int Lines;
        }

        private const int MaxLines = 256;
        public Action<string> Preview;
        private bool _scrollToTop;
        private int _totalLines;
        public void BeginReply() => _scrollToTop = true;
        public void ScrollToTop() => _scrollToTop = true;
        private const int MaxPlainLength = 512;
        private readonly List<Entry> _entries = new(MaxLines);
        private readonly StringBuilder _sb = new();
        private bool _disposed = false;
        private bool _dirty;

        public Label OutputWindow { get; }
        public IReadOnlyList<AEntity> PlayersData => ServiceLocator.Players.GetAllPlayers();
        public MapGenerator Generator => ServiceLocator.Services.TryGet(out MapGenerator map) ? map : null;
        public readonly CommandManager CommandManager;
        public readonly ScriptFileManager scriptFileManager;

        public ScriptEditorPresenter ScriptEditor { get; private set; }
        public RiveRuntime ScriptInterpreter { get; private set; }

        public CommandContext(
            Label output,
            CommandManager commandManager,
            ScriptEditorPresenter scriptEditor,
            RiveRuntime scriptInterpreter)
        {
            OutputWindow = output;
            CommandManager = commandManager;

            scriptFileManager = new ScriptFileManager(ServiceLocator.GetService<IAsyncPersistentStorage>());

            ScriptEditor = scriptEditor;
            ScriptInterpreter = scriptInterpreter;

        }

        public void Display(string message)
        {
            if (_disposed || message == null) return;
            string[] lines = UiKit.Limit(message, MaxLines * MaxPlainLength).Split('\n');
            int start = Mathf.Max(0, lines.Length - MaxLines);
            int count = lines.Length - start;
            string text;
            if (count == 1)
            {
                text = UiKit.Limit(lines[start], MaxPlainLength);
            }
            else
            {
                _sb.Clear();
                for (int i = start; i < lines.Length; i++)
                {
                    if (i > start) _sb.Append('\n');
                    _sb.Append(UiKit.Limit(lines[i], MaxPlainLength));
                }
                text = _sb.ToString();
            }

            _entries.Add(new Entry { Text = text, Lines = count });
            _totalLines += count;
            while (_totalLines > MaxLines && _entries.Count > 0)
            {
                _totalLines -= _entries[0].Lines;
                _entries.RemoveAt(0);
            }
            _dirty = true;
            Preview?.Invoke(message);
        }

        public void DisplayPlain(string message) => Display(UiKit.Limit(message, MaxPlainLength));

        // Many lines of one frame build the text once. Newest entries appear at the top; scrolling down reads older ones.
        public void Flush()
        {
            if (_disposed || (!_dirty && !_scrollToTop)) return;
            var scroll = OutputWindow.GetFirstAncestorOfType<ScrollView>();
            bool resetScroll = _scrollToTop;
            _scrollToTop = false;

            if (_dirty)
            {
                _dirty = false;
                _sb.Clear();
                for (int i = _entries.Count - 1; i >= 0; i--)
                    _sb.AppendLine(_entries[i].Text);

                string text = _sb.ToString();
                if (OutputWindow.text != text)
                    OutputWindow.text = text;
            }

            if (scroll != null && resetScroll)
            {
                scroll.scrollOffset = Vector2.zero;
                scroll.verticalScroller.value = 0f;
                scroll.schedule.Execute(() =>
                {
                    if (_disposed) return;
                    scroll.scrollOffset = Vector2.zero;
                    scroll.verticalScroller.value = 0f;
                });
            }
        }

        public void Clear()
        {
            if (_disposed) return;

            _entries.Clear();
            _totalLines = 0;
            _scrollToTop = false;
            Preview?.Invoke(string.Empty);
            _sb.Clear();
            _dirty = false;
            OutputWindow.text = string.Empty;
            var scroll = OutputWindow.GetFirstAncestorOfType<ScrollView>();
            if (scroll != null)
            {
                scroll.scrollOffset = Vector2.zero;
                scroll.verticalScroller.value = 0f;
            }
        }


        public void Dispose()
        {
            if (!_disposed)
            {
                _sb.Clear();
                Preview = null;
                _disposed = true;
            }
        }
    }
}
