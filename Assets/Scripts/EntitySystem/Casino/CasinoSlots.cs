using System;
using UnityEngine;

// The face of the former machine. It plays nothing: the script stays only while ClobalCanvas.prefab refers to it.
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
