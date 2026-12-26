using System.Threading;
using R3;
using Cysharp.Threading.Tasks;
public static class ServiceLocator
{
    public static ServiceContainer Services { get; } = ServiceContainer.Shared;
    public static T GetService<T>() where T : class
    {
        return Services.Get<T>();
    }
    public static PlayerContainer Players { get; } = new PlayerContainer();

    public static bool Register<T>(T service, bool disposeOnClear = true, bool application = false) where T : class
    {
        if (Services.Register(service, disposeOnClear, application)) return true;

        string message = service == null
            ? $"ServiceLocator: отказ регистрации {typeof(T).Name}: сервис null"
            : $"ServiceLocator: отказ регистрации {typeof(T).Name}: тип уже зарегистрирован";
        RavineLog.Error(message);
        return false;
    }

    public static T Replace<T>(T service) where T : class
        => Services.Replace(service);

    public static Observable<Unit> WhenPlayersNonEmpty()
    {
        if (Players.GetAllPlayers().Count > 0)
            return Observable.Return(Unit.Default);
        
        return Players.OnPlayersBecameNonEmpty;
    }

    public static async UniTask<T> WaitUntilServiceReady<T>(CancellationToken cancellationToken = default) where T : class
    {
        T service;
        while (!ServiceLocator.Services.TryGet(out service))
        {
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }
        return service;
    }

    public static void ClearSession()
    {
        Players.Clear();
        Services.ClearSession();
    }

    public static void ClearAll()
    {
        Services.Clear();
        Players.Clear();
    }
}