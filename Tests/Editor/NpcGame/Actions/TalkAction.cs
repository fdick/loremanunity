using Loreman.Npc;

namespace Game
{
    public sealed class TalkAction : TalkActionBase
    {
        private int _ticks;

        public override NpcStatus OnEnter(NpcContext ctx)
        {
            _ticks = 0;
            GameProbe.Talked.Add(Dialogue);
            return NpcStatus.Running;
        }

        public override NpcStatus OnTick(NpcContext ctx, float dt) => ++_ticks >= 2 ? NpcStatus.Success : NpcStatus.Running;
    }
}
