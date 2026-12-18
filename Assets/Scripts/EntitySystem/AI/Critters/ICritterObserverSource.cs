using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public interface ICritterObserverSource
    {
        int CollectObservers(NativeArray<float2> buffer, int max);
    }
}
