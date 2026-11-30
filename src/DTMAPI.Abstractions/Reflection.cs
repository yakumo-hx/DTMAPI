using System;

namespace DTMAPI.Abstractions
{
    /// <summary>Exact BCL reflection over caller-owned objects. Calls execute synchronously on the Runtime main thread.
    /// Dispose wrappers promptly. Owner closure invalidates retained wrappers. This is not a security sandbox or a Unity lifetime check.</summary>
    public interface IReflectionHelper
    {
        IReflectedField<T> GetField<T>(object target, string name);
        IReflectedField<T> GetStaticField<T>(Type type, string name);
        bool TryGetField<T>(object target, string name, out IReflectedField<T>? field);
        bool TryGetStaticField<T>(Type type, string name, out IReflectedField<T>? field);
        IReflectedProperty<T> GetProperty<T>(object target, string name);
        IReflectedProperty<T> GetStaticProperty<T>(Type type, string name);
        bool TryGetProperty<T>(object target, string name, out IReflectedProperty<T>? property);
        bool TryGetStaticProperty<T>(Type type, string name, out IReflectedProperty<T>? property);
        IReflectedMethod GetMethod(object target, string name, Type[] parameterTypes);
        IReflectedMethod GetStaticMethod(Type type, string name, Type[] parameterTypes);
        bool TryGetMethod(object target, string name, Type[] parameterTypes, out IReflectedMethod? method);
        bool TryGetStaticMethod(Type type, string name, Type[] parameterTypes, out IReflectedMethod? method);
    }

    public interface IReflectedField<T> : IDisposable
    {
        bool CanWrite { get; }
        T GetValue();
        void SetValue(T value);
    }

    public interface IReflectedProperty<T> : IDisposable
    {
        bool CanWrite { get; }
        T GetValue();
        void SetValue(T value);
    }

    public interface IReflectedMethod : IDisposable
    {
        Type ReturnType { get; }
        T Invoke<T>(params object?[] arguments);
        void Invoke(params object?[] arguments);
    }

    public static class DtmHelperExtensions
    {
        public static IReflectionHelper GetReflection(this IDtmHelper helper) =>
            helper.GetRequiredService<IReflectionHelper>("0.6.2", "0.6.2");
    }
}
