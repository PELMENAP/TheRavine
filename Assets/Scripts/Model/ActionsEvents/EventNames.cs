using UnityEngine;
public interface IGameEvent { }

public struct PickUpEvent : IGameEvent { public long Position; public byte Level; public bool Aimed; }
public struct MineEvent : IGameEvent { public long Position; public byte Level; public float Seconds; }
public struct PlaceEvent : IGameEvent { public long Position; public byte Level; }
public struct PickUpResultEvent : IGameEvent { public long Position; public byte Level; public int PrefabId; public int Amount; public bool Ok; }
public struct PlaceResultEvent : IGameEvent { public long Position; public byte Level; public bool Ok; public byte Edit; public byte Placement; public byte Flaw; public byte Defect; }
public struct DepositResultEvent : IGameEvent { public int ObjectId; public byte Result; public byte Flaw; public byte Defect; }
public struct NothingHeldEvent : IGameEvent { }
public struct MarketResultEvent : IGameEvent { public byte Action; public int ObjectId; public int Reserved; public int Taken; public byte Result; public int LotId; public int Filled; }
public struct MarketGoodsEvent : IGameEvent { public int ObjectId; public int Amount; }
public struct MarketLineEvent : IGameEvent { public byte Kind; public int ObjectId; public long Price; public long Other; public long Reference; public int Quantity; public int LotId; }
public struct LobbyResultEvent : IGameEvent { public byte Result; public byte Error; public int LawId; public long Offer; public long Asked; }
public struct CasinoResultEvent : IGameEvent { public byte Verb; public byte Result; public long Win; public long Balance; public long Limit; public bool CanGamble; public byte Card; public byte[] Grids; }
public struct EatResultEvent : IGameEvent { public int ObjectId; public byte Result; public byte Flaw; public byte Defect; }
public struct ForageResultEvent : IGameEvent { public byte Result; }
public struct MarkResultEvent : IGameEvent { public byte Kind; public bool Ok; }
public struct CourtResultEvent : IGameEvent { public byte Result; }
public struct CourtOutcomeEvent : IGameEvent { public byte Outcome; }
public struct PlaceBlueprintResultEvent : IGameEvent { public long Anchor; public int BlueprintId; public int Placed; public int Failed; public byte Refusal; public byte Edit; public byte Placement; public int[] Spent; }
public struct BuildResultEvent : IGameEvent { public byte Result; }
public struct RestResultEvent : IGameEvent { public byte Result; public bool Resting; }
// A unit of the owner wore out in use.
public struct ThingBrokeEvent : IGameEvent { public ushort ObjectId; public byte Flaw; public byte Defect; }
public struct FightResultEvent : IGameEvent { public byte Act; public byte Result; public float Ready; }
// A blow of the local player that was let go too early falls in Seconds; zero: it no longer waits.
public struct BlowWaitsEvent : IGameEvent { public byte Act; public float Seconds; }
public struct AimAddition : IGameEvent { public Vector2 Position; }
public struct CameraPlace : IGameEvent { public float scale; public float yaw; public float pitch; }
public struct ViewPress : IGameEvent { public bool OverUi; }
// The press can no longer become a click.
public struct ViewPressLost : IGameEvent { }
// The local player began to hold a blow, or ended it: Held is negative when no blow came of it.
public struct StrikeChargeEvent : IGameEvent { public bool Active; public float Held; }
public struct ViewClick : IGameEvent { public Vector2 Position; public bool OverUi; }
public struct OwnerDamagedEvent : IGameEvent { }
public struct BodyChangedEvent : IGameEvent { public bool Heir; public byte Cause; }