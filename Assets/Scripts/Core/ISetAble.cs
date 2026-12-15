using System.Threading;
using Cysharp.Threading.Tasks;

public interface ISetAble
{
    UniTask SetUpAsync(CancellationToken token);
    void BreakUp();
}
