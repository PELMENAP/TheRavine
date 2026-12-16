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
        private readonly Queue<string> _lines = new(MaxLines);
        private Utf16ValueStringBuilder _sb = ZString.CreateStringBuilder();
        private bool _disposed = false;

        public TextMeshProUGUI OutputWindow { get; }
        public IReadOnlyList<AEntity> PlayersData => ServiceLocator.Players.GetAllPlayers();
        public MapGenerator Generator => ServiceLocator.Services.TryGet(out MapGenerator map) ? map : null;
        public readonly GameObject Graphy;
        public readonly CommandManager CommandManager;
        public readonly ScriptFileManager scriptFileManager;

        public ScriptEditorPresenter ScriptEditor { get; private set; }
        public RiveRuntime ScriptInterpreter { get; private set; }

        public CommandContext(
            TextMeshProUGUI output, 
            CommandManager commandManager, 
            GameObject graphy,
            ScriptEditorPresenter scriptEditor,
            RiveRuntime scriptInterpreter)
        {
            OutputWindow = output;
            Graphy = graphy;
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

            _sb.Clear();
            foreach (var line in _lines)
                _sb.AppendLine(line);

            OutputWindow.text = _sb.ToString();
        }

        public void Clear()
        {
            if (_disposed) return;
            
            _lines.Clear();
            _sb = ZString.CreateStringBuilder();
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