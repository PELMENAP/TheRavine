using System;
using UnityEngine;

public sealed partial class SimulationRules
{
    // Colonies that exist only on the exchange. Off, the market holds living traders and the maker alone.
    [SerializeField] private bool shadowMarketEnabled = true;
    [SerializeField] private int shadowColonies = 4;
    // Mean seconds between two rounds of offers of one shadow, and the most units of one offer.
    [SerializeField] private float shadowInterval = 20f;
    [SerializeField] private int shadowQuantity = 3;
    // Living lots of a good, the maker aside, from which the shadows leave it alone.
    [SerializeField] private int shadowYieldLots = 4;
    // Money of one shadow, lent by the vault, and units of each good all of them hold; every interval moves one unit and one step of money back
    // towards these.
    [SerializeField] private long shadowPurse = 100;
    [SerializeField] private int shadowShelf = 10;
    [SerializeField] private float shadowSupplyInterval = 120f;
    [SerializeField] private long shadowPurseStep = 10;
    // The largest share the mood of the market moves a reference price by; at every quote the mood is pulled to what the shelf says and wanders.
    [SerializeField, Range(0f, 0.9f)] private float shadowPriceSwing = 0.25f;
    [SerializeField, Range(0f, 1f)] private float shadowMoodPull = 0.1f;
    [SerializeField, Range(0f, 1f)] private float shadowMoodWander = 0.35f;

    public bool ShadowMarketEnabled => economyEnabled && shadowMarketEnabled;
    public int ShadowColonies => shadowColonies;
    public float ShadowInterval => shadowInterval;
    public int ShadowQuantity => shadowQuantity;
    public int ShadowYieldLots => shadowYieldLots;
    public long ShadowPurse => shadowPurse;
    public int ShadowShelf => shadowShelf;
    public float ShadowSupplyInterval => shadowSupplyInterval;
    public long ShadowPurseStep => shadowPurseStep;
    public float ShadowPriceSwing => shadowPriceSwing;
    public float ShadowMoodPull => shadowMoodPull;
    public float ShadowMoodWander => shadowMoodWander;

    private void ValidateShadowMarket()
    {
        shadowColonies = Mathf.Clamp(shadowColonies, 0, 16);
        if (!(shadowInterval >= 1f)) shadowInterval = 1f;
        shadowQuantity = Mathf.Clamp(shadowQuantity, 1, maxOrderQuantity);
        shadowYieldLots = Mathf.Max(shadowYieldLots, 0);
        shadowPurse = Math.Clamp(shadowPurse, 0L, MaxPriceBound);
        shadowShelf = Mathf.Clamp(shadowShelf, 0, MaxQuantityBound);
        if (!(shadowSupplyInterval >= 1f)) shadowSupplyInterval = 1f;
        shadowPurseStep = Math.Clamp(shadowPurseStep, 0L, MaxPriceBound);
        shadowPriceSwing = shadowPriceSwing >= 0f ? Mathf.Min(shadowPriceSwing, 0.9f) : 0f;
        shadowMoodPull = Mathf.Clamp01(shadowMoodPull);
        shadowMoodWander = Mathf.Clamp01(shadowMoodWander);
    }
}
