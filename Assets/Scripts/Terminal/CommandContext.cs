using System;
using Cysharp.Text;
using System.Collections.Generic;
using UnityEngine.UIElements;
using UnityEngine;

using TheRavine.Generator;
using TheRavine.EntityControl;

namespace TheRavine.Base
{
    public class CommandContext : IDisposable
    {
        private const int MaxLines = 50;
        private const int MaxPlainLength = 512;
        private readonly Queue<string> _lines = new(MaxLines);
        private Utf16ValueStringBuilder _sb = ZString.CreateStringBuilder();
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
                if (_lines.Count == MaxLines) _lines.Dequeue();
                _lines.Enqueue(UiKit.Limit(line, MaxPlainLength));
            }
            _dirty = true;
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
            if (OutputWindow.text == text) return;
            OutputWindow.text = text;
            var scroll = OutputWindow.GetFirstAncestorOfType<ScrollView>();
            if (scroll != null) scroll.schedule.Execute(() => scroll.verticalScroller.value = scroll.verticalScroller.highValue);
        }

        public void Clear()
        {
            if (_disposed) return;

            _lines.Clear();
            _sb.Clear();
            _dirty = false;
            OutputWindow.text = string.Empty;
        }


        public void Dispose()
        {
            if (!_disposed)
            {
                _sb.Dispose();
                _disposed = true;
            }
        }
    }
}
