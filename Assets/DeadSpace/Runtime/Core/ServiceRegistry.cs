using System;
using System.Collections.Generic;

namespace DeadSpace.Core
{
    /// <summary>
    /// Minimal service locator filled once by the composition root (App/GameBootstrap).
    /// Systems resolve their dependencies at startup and cache them. Never call Get in a hot path.
    /// </summary>
    public static class ServiceRegistry
    {
        private static readonly Dictionary<Type, object> Services = new();

        public static void Register<T>(T service) where T : class
        {
            if (service == null) throw new ArgumentNullException(nameof(service));
            Services[typeof(T)] = service;
        }

        public static T Get<T>() where T : class
        {
            if (Services.TryGetValue(typeof(T), out var service)) return (T)service;
            throw new InvalidOperationException($"Service {typeof(T).Name} is not registered.");
        }

        public static bool TryGet<T>(out T service) where T : class
        {
            if (Services.TryGetValue(typeof(T), out var obj))
            {
                service = (T)obj;
                return true;
            }
            service = null;
            return false;
        }

        public static void Unregister<T>() where T : class => Services.Remove(typeof(T));

        /// <summary>Disposes every registered IDisposable and clears the registry (app shutdown, tests).</summary>
        public static void Clear()
        {
            foreach (var service in Services.Values)
                (service as IDisposable)?.Dispose();
            Services.Clear();
        }
    }
}
