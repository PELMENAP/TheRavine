using System;
using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public sealed class HumanMind : ICreatureMind
    {
        private IController controller;
        private readonly Func<float2, float2> toWorld;
        private Func<bool> sprintHeld;
        private CreatureAct pendingAct;
        private long pendingTarget;
        private int pendingObjectId;
        private byte pendingLevel;
        private byte pendingKind;
        private float2 pendingAim;
        private float pendingHeld;

        public HumanMind(IController controller, Func<float2, float2> toWorld, Func<bool> sprintHeld = null)
        {
            this.controller = controller;
            this.toWorld = toWorld;
            this.sprintHeld = sprintHeld;
        }

        public static GestureBinding Binding(string name) => name switch
        {
            "circle" => GestureBinding.Fuel,
            "cross" => GestureBinding.Danger,
            "arrow" => GestureBinding.Build,
            "wave" => GestureBinding.Guard,
            _ => GestureBinding.None
        };

        public void QueueGesture(GestureBinding binding)
        {
            switch (binding)
            {
                case GestureBinding.Fuel: QueueAct(CreatureAct.Mark, kind: (byte)TaskKind.BringFuel); break;
                case GestureBinding.Danger: QueueAct(CreatureAct.Mark, kind: ColonyMarks.Danger); break;
                case GestureBinding.Build: QueueAct(CreatureAct.Build); break;
                case GestureBinding.Guard: QueueFight(FightAct.Guard, toWorld(new float2(0f, 1f))); break;
            }
        }

        public void Bind(IController value) => controller = value;

        public void QueueAct(CreatureAct act, long target = 0L, int objectId = 0, byte level = 0, byte kind = 0)
        {
            pendingAct = act;
            pendingTarget = target;
            pendingObjectId = objectId;
            pendingLevel = level;
            pendingKind = kind;
        }

        // The aim is that of the click, not of the moment the act leaves.
        public void QueueFight(FightAct act, float2 aim, float held = 0f)
        {
            QueueAct(CreatureAct.Fight, kind: (byte)act);
            pendingAim = aim;
            pendingHeld = held;
        }

        public CreatureDecision Decide(in CreatureSenses senses)
        {
            var decision = new CreatureDecision();
            if (controller != null)
            {
                decision.Move = toWorld(controller.GetMove());
                var aim = controller.GetAim();
                decision.Aim = new float2(aim.x, aim.y);
            }
            decision.Sprint = sprintHeld != null && sprintHeld();
            decision.Act = pendingAct;
            decision.Target = pendingTarget;
            decision.ObjectId = pendingObjectId;
            decision.Level = pendingLevel;
            decision.Kind = pendingKind;
            if (pendingAct == CreatureAct.Fight)
            {
                decision.Aim = pendingAim;
                decision.Held = pendingHeld;
            }
            pendingAct = CreatureAct.None;
            return decision;
        }
    }
}
