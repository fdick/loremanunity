using Loreman.Npc;

namespace Game
{
    public sealed class ReputationQuery : ReputationQueryBase
    {
        protected override bool Answer(NpcContext ctx, out int result)
        {
            result = With == System.Guid.Empty ? 0 : GameProbe.Reputation;
            return true;
        }
    }
}
