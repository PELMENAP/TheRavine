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
        private const int MaxLines = 256;
        public Action<string> Preview;
        private bool _startOfReply;
        private int _removedLines, _renderedLines;
        public void BeginReply() => _startOfReply = true;
        private const int MaxPlainLength = 512;
        private readonly Queue<string> _lines = new(MaxLines);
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
            foreach (string line in UiKit.Limit(message, MaxLines * MaxPlainLength).Split('\n'))
            {
                if (_lines.Count == MaxLines)
                {
                    _lines.Dequeue();
                    _removedLines++;
                }
                _lines.Enqueue(UiKit.Limit(line, MaxPlainLength));
            }
            _dirty = true;
            Preview?.Invoke(message);
        }

        public void DisplayPlain(string message) => Display(UiKit.Limit(message, MaxPlainLength));

        // Many lines of one frame build the text once.
        public void Flush()
        {
            if (_disposed || !_dirty) return;
            _dirty = false;

            _sb.Clear();
            foreach (var line in _lines)
                _sb.AppendLine(line);

            string text = _sb.ToString();
            int removed = _removedLines;
            _removedLines = 0;
            if (OutputWindow.text == text && !_startOfReply) return;
            var scroll = OutputWindow.GetFirstAncestorOfType<ScrollView>();
            bool follow = scroll != null && scroll.verticalScroller.value >= scroll.verticalScroller.highValue - 1f;
            float previousHeight = OutputWindow.layout.height;
            if (removed > 0 && _renderedLines > 0)
                previousHeight *= Mathf.Max(0, _renderedLines - removed) / (float)_renderedLines;
            _renderedLines = _lines.Count;
            bool start = _startOfReply;
            _startOfReply = false;
            OutputWindow.text = text;
            if (scroll != null && (start || follow))
            {
                scroll.schedule.Execute(() =>
                {
                    if (_disposed) return;
                    float end = Mathf.Max(0f, scroll.verticalScroller.highValue);
                    scroll.verticalScroller.value = start ? Mathf.Clamp(float.IsFinite(previousHeight) ? previousHeight : 0f, 0f, end) : end;
                });
            }
        }

        public void Clear()
        {
            if (_disposed) return;

            _lines.Clear();
            _removedLines = _renderedLines = 0;
            _startOfReply = false;
            Preview?.Invoke(string.Empty);
            _sb.Clear();
            _dirty = false;
            OutputWindow.text = string.Empty;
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
