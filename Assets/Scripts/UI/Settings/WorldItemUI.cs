using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using TMPro;
using System;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class WorldItemUI : MonoBehaviour
    {
        [Header("UI Components")]
        [SerializeField] private TextMeshProUGUI worldNameText, lastSaveTimeText;
        [SerializeField, FormerlySerializedAs("cycleCountText")] private TextMeshProUGUI generationText;
        [SerializeField] private Button enterWorldButton, deleteWorldButton, editSettingsButton;
        [SerializeField] private Image worldIcon;
        
        [Header("Icons")]
        [SerializeField] private Sprite defaultWorldIcon, currentWorldIcon;

        private string worldName;
        private Action onEnterWorld, onDeleteWorld, onEditSettings;
        private RavineLogger logger;
        private WorldRegistry worldRegistry;

        public async void Initialize(
            string worldName, 
            Action onEnterWorld, 
            Action onDeleteWorld, 
            Action onEditSettings, 
            RavineLogger logger, 
            WorldRegistry worldRegistry)
        {
            this.logger = logger;
            this.worldRegistry = worldRegistry;
            this.worldName = worldName;
            this.onEnterWorld = onEnterWorld;
            this.onDeleteWorld = onDeleteWorld;
            this.onEditSettings = onEditSettings;

            SetupUI();
            BindButtons();
            await UpdateWorldInfoAsync();
        }

        public void Refresh()
        {
            if (worldRegistry == null) return;
            UpdateWorldInfoAsync().Forget();
        }

        private void SetupUI()
        {
            if (worldNameText != null)
                worldNameText.text = worldName;
            
            if (generationText != null)
                generationText.text = "";
        }

        private void BindButtons()
        {
            enterWorldButton?.onClick.AddListener(() => onEnterWorld?.Invoke());
            deleteWorldButton?.onClick.AddListener(() => onDeleteWorld?.Invoke());
            editSettingsButton?.onClick.AddListener(() => onEditSettings?.Invoke());
        }

        private async UniTask UpdateWorldInfoAsync()
        {
            try
            {
                if (!await worldRegistry.ExistsAsync(worldName))
                {
                    SetErrorState("Данные недоступны");
                    return;
                }

                var (worldState, worldConfiguration) = await worldRegistry.LoadWorldDataAsync(worldName);
                
                UpdateWorldNameDisplay(worldConfiguration.worldName);
                UpdateLastSaveTime(worldState.lastSaveTime);
                UpdateGeneration(worldState.lineGeneration);
                UpdateWorldIcon();
            }
            catch (Exception ex)
            {
                logger.LogWarning($"Не удалось загрузить информацию о мире {worldName}: {ex.Message}");
                SetErrorState("Ошибка загрузки");
            }
        }

        private void UpdateWorldNameDisplay(string displayName)
        {
            if (worldNameText == null) return;
            
            bool isCurrent = worldRegistry.CurrentWorldName == worldName;
            worldNameText.text = isCurrent ? $"{displayName} (Текущий)" : displayName;
        }

        private void UpdateLastSaveTime(long lastSaveTime)
        {
            if (lastSaveTimeText == null) return;

            if (lastSaveTime > 0)
            {
                var saveTime = DateTimeOffset.FromUnixTimeSeconds(lastSaveTime);
                lastSaveTimeText.text = FormatLastSaveTime(saveTime);
            }
            else
            {
                lastSaveTimeText.text = "Новый мир";
            }
        }

        private void UpdateGeneration(int generation)
        {
            if (generationText != null)
            {
                generationText.text = generation > 0 ? $"Поколение рода: {generation}" : "";
            }
        }

        private void UpdateWorldIcon()
        {
            if (worldIcon == null) return;

            bool isCurrent = worldRegistry.CurrentWorldName == worldName;
            Sprite icon = isCurrent && currentWorldIcon != null ? currentWorldIcon : defaultWorldIcon;
            if (icon != null)
                worldIcon.sprite = icon;
        }

        private string FormatLastSaveTime(DateTimeOffset saveTime)
        {
            var now = DateTimeOffset.Now;
            var diff = now - saveTime;
            
            if (diff.TotalMinutes < 1) return "Только что";
            if (diff.TotalHours < 1) return $"{(int)diff.TotalMinutes} мин назад";
            if (diff.TotalDays < 1) return $"{(int)diff.TotalHours} ч назад";
            if (diff.TotalDays < 30) return $"{(int)diff.TotalDays} дн назад";
            
            return saveTime.ToString("dd.MM.yyyy");
        }

        private void SetErrorState(string message)
        {
            if (lastSaveTimeText != null)
                lastSaveTimeText.text = message;
            
            if (generationText != null)
                generationText.text = "";
        }

        private void OnDestroy()
        {
            enterWorldButton?.onClick.RemoveAllListeners();
            deleteWorldButton?.onClick.RemoveAllListeners();
            editSettingsButton?.onClick.RemoveAllListeners();
        }
    }
}