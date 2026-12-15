namespace Lumeo.Internal;

/// <summary>
/// Resolves the <see cref="TimeProvider"/> a time-driven component runs on: the one the app
/// registered in DI (tests and apps that want a controllable clock), otherwise the system clock.
/// Resolved through <see cref="IServiceProvider.GetService"/> so a missing registration is
/// not an error.
/// </summary>
internal static class LumeoClock
{
    public static TimeProvider Resolve(IServiceProvider services) =>
        (TimeProvider?)services.GetService(typeof(TimeProvider)) ?? TimeProvider.System;
}
