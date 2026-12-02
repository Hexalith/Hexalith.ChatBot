using System.Reflection;

namespace Hexalith.ChatBot.Server.Tests;

/// <summary>Injects authority changes after real asynchronous store boundaries complete.</summary>
internal class TrustedAuthorityBoundaryProxy : DispatchProxy
{
    private object _inner = null!;
    private Action<string> _after = null!;
    private Action<string>? _before;

    /// <summary>Records the protected calls made through the real implementation.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Wraps an existing store and optionally runs hooks around its real operations.</summary>
    public static T Create<T>(T inner, Action<string> after, Action<string>? before = null) where T : class
    {
        T wrapped = Create<T, TrustedAuthorityBoundaryProxy>();
        TrustedAuthorityBoundaryProxy proxy = (TrustedAuthorityBoundaryProxy)(object)wrapped;
        proxy._inner = inner;
        proxy._after = after;
        proxy._before = before;
        return wrapped;
    }

    /// <inheritdoc/>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        MethodInfo method = targetMethod!;
        Calls.Add(method.Name);
        _before?.Invoke(method.Name);
        object? result = method.Invoke(_inner, BindingFlags.DoNotWrapExceptions, binder: null, parameters: args, culture: null);
        Type type = method.ReturnType;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            return GetType().BaseType!.GetMethod(nameof(CompleteTask), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(type.GenericTypeArguments[0]).Invoke(this, [result, method.Name]);
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            return GetType().BaseType!.GetMethod(nameof(CompleteValueTask), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(type.GenericTypeArguments[0]).Invoke(this, [result, method.Name]);
        }
        _after(method.Name);
        return result;
    }

    private async Task<T> CompleteTask<T>(Task<T> task, string method)
    {
        T result = await task.ConfigureAwait(false);
        await Task.Yield();
        _after(method);
        return result;
    }

    private async ValueTask<T> CompleteValueTask<T>(ValueTask<T> task, string method)
    {
        T result = await task.ConfigureAwait(false);
        await Task.Yield();
        _after(method);
        return result;
    }
}
