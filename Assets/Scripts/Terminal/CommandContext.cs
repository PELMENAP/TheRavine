using System;
using Cysharp.Text;
using System.Collections.Generic;
using TMPro;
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

        public TextMeshProUGUI OutputWindow { get; }
        public IReadOnlyList<AEntity> PlayersData => ServiceLocator.Players.GetAllPlayers();
        public MapGenerator Generator => ServiceLocator.Services.TryGet(out MapGenerator map) ? map : null;
        public readonly CommandManager CommandManager;
        public readonly ScriptFileManager scriptFileManager;

        public ScriptEditorPresenter ScriptEditor { get; private set; }
        public RiveRuntime ScriptInterpreter { get; private set; }

        public CommandContext(
            TextMeshProUGUI output, 
            CommandManager commandManager, 
            ScriptEditorPresenter scriptEditor,
            RiveRuntime scriptInterpreter)
        {
            OutputWindow = output;
            CommandManager = commandManager;

            scriptFileManager = new ScriptFileManager(ServiceLocator.GetService<IAsyncPersistentStorage>());
            
            ScriptEditor = scriptEditor;
            ScriptInterpreter = scriptInterpreter;

            if (!string.IsNullOrEmpty(output.text))
            {
                var current = output.text.Split('\n');
                foreach (var line in current)
                    _lines.Enqueue(line);
                _sb.Append(output.text);
            }
        }

        public void Display(string message)
        {
            if (_disposed) return;
            
            _lines.Enqueue(message);
            if (_lines.Count > MaxLines)
                _lines.Dequeue();
            _dirty = true;
        }

        // Text of a script or a creature: bounded, its markup is shown as written.
        public void DisplayPlain(string message)
        {
            const string close = "</noparse>";
            if (message.Length > MaxPlainLength) message = message.Substring(0, MaxPlainLength) + "…";
            int at;
            while ((at = message.IndexOf(close, StringComparison.OrdinalIgnoreCase)) >= 0) message = message.Remove(at, close.Length);
            Display("<noparse>" + message + close);
        }

        // Many lines of one frame build the text once.
        public void Flush()
        {
            if (_disposed || !_dirty) return;
            _dirty = false;

            _sb.Clear();
            foreach (var line in _lines)
                _sb.AppendLine(line);

            OutputWindow.text = _sb.ToString();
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