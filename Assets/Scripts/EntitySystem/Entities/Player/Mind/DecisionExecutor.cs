using UnityEngine;

namespace TheRavine.EntityControl
{
    public sealed class DecisionExecutor
    {
        private float sinceMove;

        public void Restart() => sinceMove = 0f;

        public void Execute(in CreatureDecision decision, float dt, float sendInterval, float movementMinimum, IBodyRequests body)
        {
            Vector2 direction = new(decision.Move.x, decision.Move.y);
            float speed = Mathf.Clamp(direction.magnitude, 0f, 1f);
            if (speed < movementMinimum) direction = Vector2.zero;

            sinceMove += dt;
            if (sinceMove >= sendInterval)
            {
                body.SendMove(direction.normalized, speed, decision.Sprint);
                sinceMove = 0f;
            }

            switch (decision.Act)
            {
                case CreatureAct.Place: body.RequestPlace(decision.Target, decision.ObjectId, decision.Level); break;
                case CreatureAct.PickUp: body.RequestPickUp(decision.Target, decision.Level); break;
                case CreatureAct.Court: body.RequestCourt(); break;
                case CreatureAct.Deposit: body.RequestDeposit(decision.ObjectId); break;
                case CreatureAct.Mark: body.RequestMark(decision.Kind); break;
                case CreatureAct.Blueprint: body.RequestBlueprint(decision.Target, decision.ObjectId); break;
                case CreatureAct.Build: body.RequestBuild(); break;
                case CreatureAct.Rest: body.RequestRest(); break;
                case CreatureAct.Eat: body.RequestForage(); break;
                case CreatureAct.Fight: body.RequestFight((FightAct)decision.Kind, decision.Aim, decision.Held); break;
                case CreatureAct.Craft: body.RequestCraft(in decision.Mix, (CraftAmbient)decision.Kind); break;
            }
        }
    }
}
