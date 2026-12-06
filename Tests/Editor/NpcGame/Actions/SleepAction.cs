using Loreman.Npc;

namespace Game
{
    // The class made by Loreman for the action Sleep, filled in the way a game does it: it sleeps as long as the parameter says, then wakes (the named outcome Woke).
    public sealed class SleepAction : SleepActionBase
    {
        private float _left;

        public override NpcStatus OnEnter(NpcContext ctx)
        {
            GameProbe.Slept.Add(Hours);
            _left = Hours;
            return NpcStatus.Running;
        }

        public override NpcStatus OnTick(NpcContext ctx, float dt)
        {
            _left -= dt;
            return _left <= 0 ? Succeed(ctx, Outcomes.Woke) : NpcStatus.Running;
        }
    }
}
