using UnityEngine;

public sealed partial class SimulationRules
{
    [SerializeField] private bool economyEnabled;
    [SerializeField] private long playerStartMoney;
    [SerializeField] private long colonyStartMoney = 1000;
    [SerializeField] private long vaultStartMoney = 100000;
    [SerializeField] private float moneyDecayInterval = 600f;
    [SerializeField, Range(0f, 1f)] private float moneyDecayShare = 0.01f;

    public bool EconomyEnabled => economyEnabled;
    public long PlayerStartMoney => playerStartMoney;
    public long ColonyStartMoney => colonyStartMoney;
    public long VaultStartMoney => vaultStartMoney;
    public float MoneyDecayInterval => moneyDecayInterval;
    public float MoneyDecayShare => moneyDecayShare;

    private void ValidateEconomy()
    {
        playerStartMoney = System.Math.Max(playerStartMoney, 0L);
        colonyStartMoney = System.Math.Max(colonyStartMoney, 0L);
        vaultStartMoney = System.Math.Max(vaultStartMoney, 0L);
        if (!(moneyDecayInterval >= 1f)) moneyDecayInterval = 1f;
        moneyDecayShare = moneyDecayShare >= 0f ? Mathf.Min(moneyDecayShare, 1f) : 0f;
    }
}
