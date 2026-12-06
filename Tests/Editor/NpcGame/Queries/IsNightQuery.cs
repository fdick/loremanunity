using Loreman.Npc;

namespace Game
{
    public sealed class IsNightQuery : IsNightQueryBase
    {
        protected override bool Answer(NpcContext ctx, out bool result)
        {
            result = GameProbe.Night;
            return true;
        }
    }
}
