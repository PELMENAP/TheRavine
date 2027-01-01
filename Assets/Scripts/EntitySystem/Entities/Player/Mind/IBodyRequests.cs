using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntityControl
{
    public interface IBodyRequests
    {
        void SendMove(Vector2 direction, float speed, bool sprint);
        bool RequestPlace(long cell, int objectId, byte level);
        bool RequestPickUp(long cell, byte level);
        bool RequestCourt();
        bool RequestDeposit(int objectId);
        bool RequestMark(byte kind);
        bool RequestBlueprint(long anchorCell, int blueprintId);
        bool RequestBuild();
        bool RequestRest();
        bool RequestForage();
        bool RequestFight(FightAct act, float2 aim, float held);
        bool RequestCraft(in CraftMix mix, CraftAmbient ambient);
    }
}
