namespace Loreman.Npc
{
    /// <summary>
    /// The base of a query class of the generated code: the arguments of the call are in <see cref="Args"/> for as long as <see cref="TryAnswer"/> runs (one object answers for every
    /// instance, so keep nothing between calls). The generated base class of each declared query puts the arguments in typed properties and the answer in a typed method.
    /// </summary>
    public abstract class NpcQuery : INpcQuery
    {
        /// <summary>The arguments of the call being answered.</summary>
        protected NpcArgs Args { get; private set; }

        bool INpcQuery.TryEvaluate(NpcContext ctx, NpcArgs args, out NpcValue result)
        {
            Args = args;
            try
            {
                return TryAnswer(ctx, out result);
            }
            finally
            {
                Args = default;
            }
        }

        /// <summary>False when it cannot be answered: then the whole condition is false.</summary>
        protected abstract bool TryAnswer(NpcContext ctx, out NpcValue result);
    }
}
