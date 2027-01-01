using System;
using UnityEngine;

// Grid dimensions for the legacy CalculateWin payline code.
public class CasinoSlots : MonoBehaviour
{
    public const byte heightCasino = 4, lengthCasino = 5;
}

[Serializable]
public struct SlotLine
{
    public GameObject line;
    public GameObject[] slots;
}
