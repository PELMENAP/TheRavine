using System;
using UnityEngine;
using UnityEngine.UI;

public class CraftPresenter : MonoBehaviour
{
    [SerializeField] private Image progress;
    [SerializeField] private GameObject craftButton;

    // The craft cells come into view and leave it with the inventory.
    public event Action<bool> ShownChanged;

    private void OnEnable() => ShownChanged?.Invoke(true);

    private void OnDisable() => ShownChanged?.Invoke(false);

    public void CraftPossible(bool isActive)
    {
        if(craftButton == null) return;
        craftButton.SetActive(isActive);
    }

    public bool FillProgressBar(float amount){
        if(progress == null) return false;
        if(progress.fillAmount >= 1)
        {
            progress.fillAmount = 0;    
            return false;
        }
        progress.fillAmount += amount;
        return true;
    }
}
