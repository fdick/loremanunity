using Loreman.Npc;

namespace Game
{
    public sealed class SayAction : SayActionBase
    {
        public override NpcStatus OnEnter(NpcContext ctx)
        {
            GameProbe.Said.Add(Text.Id);
            return NpcStatus.Success;
        }

        public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Success;
    }
}
