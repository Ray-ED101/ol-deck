using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;

namespace RayedDeck.Agent;

/// <summary>
/// WMI through its COM scripting objects, late-bound, because the
/// managed System.Management package is not in this project's offline
/// cache and a brightness reading is no reason for a new dependency.
/// Only the fixed namespaces, classes and methods the agent itself
/// names ever reach here — nothing a phone sent is a query, a class or
/// a method — and every failure is the caller's to degrade: a
/// namespace that is not installed, a class a driver never registered
/// and a COM refusal are all ordinary answers on a real PC, not
/// crashes. COM objects are released where they were made; a query's
/// instances are read into plain dictionaries before they go.
/// </summary>
internal static class Wmi
{
    /// <summary>Every instance of one fixed query as its named
    /// properties, or null when the namespace or class is not there
    /// or WMI would not answer. An empty list is a real empty answer.</summary>
    public static List<Dictionary<string, object?>>? Query(
        string wmiNamespace, string query, params string[] properties)
    {
        object? services = null;
        object? results = null;
        try
        {
            services = Connect(wmiNamespace);
            if (services is null)
            {
                return null;
            }

            results = Invoke(services, "ExecQuery", query);
            if (results is not IEnumerable instances)
            {
                return null;
            }

            var rows = new List<Dictionary<string, object?>>();
            foreach (var instance in instances)
            {
                try
                {
                    var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var name in properties)
                    {
                        row[name] = Property(instance, name);
                    }

                    rows.Add(row);
                }
                finally
                {
                    Release(instance);
                }
            }

            return rows;
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            return null;
        }
        finally
        {
            Release(results);
            Release(services);
        }
    }

    /// <summary>One fixed method on the instance a fixed query finds
    /// first, for the one WMI call the agent makes that changes
    /// anything (an internal panel's brightness). The instance is
    /// matched by the caller's own predicate over its properties, so
    /// a method can never land on a display the state did not name.</summary>
    public static bool CallFirst(
        string wmiNamespace,
        string query,
        string matchProperty,
        Func<object?, bool> matches,
        string method,
        params object[] arguments)
    {
        object? services = null;
        object? results = null;
        try
        {
            services = Connect(wmiNamespace);
            if (services is null)
            {
                return false;
            }

            results = Invoke(services, "ExecQuery", query);
            if (results is not IEnumerable instances)
            {
                return false;
            }

            foreach (var instance in instances)
            {
                try
                {
                    if (matches(Property(instance, matchProperty)))
                    {
                        _ = Invoke(instance, method, arguments);
                        return true;
                    }
                }
                finally
                {
                    Release(instance);
                }
            }

            return false;
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            return false;
        }
        finally
        {
            Release(results);
            Release(services);
        }
    }

    /// <summary>A property as text, or null when it is not text.</summary>
    public static string? Text(Dictionary<string, object?> row, string name) =>
        row.GetValueOrDefault(name) as string;

    /// <summary>A property as a whole number: WMI hands back bytes,
    /// shorts, ints and longs for the same idea depending on the
    /// class, and each is read as the number it is.</summary>
    public static long? Number(Dictionary<string, object?> row, string name) =>
        row.GetValueOrDefault(name) switch
        {
            byte value => value,
            sbyte value => value,
            short value => value,
            ushort value => value,
            int value => value,
            uint value => value,
            long value => value,
            _ => null,
        };

    public static bool? Flag(Dictionary<string, object?> row, string name) =>
        row.GetValueOrDefault(name) is bool value ? value : null;

    /// <summary>A numeric array property (a panel's offered levels, a
    /// monitor name's character codes) as whole numbers.</summary>
    public static IReadOnlyList<long> Numbers(Dictionary<string, object?> row, string name)
    {
        if (row.GetValueOrDefault(name) is not Array array)
        {
            return [];
        }

        var numbers = new List<long>();
        foreach (var item in array)
        {
            if (Number(new Dictionary<string, object?> { ["v"] = item }, "v") is { } value)
            {
                numbers.Add(value);
            }
        }

        return numbers;
    }

    public static double? Real(Dictionary<string, object?> row, string name) =>
        row.GetValueOrDefault(name) switch
        {
            float value => value,
            double value => value,
            _ => Number(row, name),
        };

    private static bool IsComFailure(Exception ex) =>
        ex is COMException or InvalidCastException or PlatformNotSupportedException
            or TargetInvocationException or MissingMethodException
            or MemberAccessException or ArgumentException or InvalidOperationException;

    private static object? Connect(string wmiNamespace)
    {
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (type is null || Activator.CreateInstance(type) is not { } locator)
        {
            return null;
        }

        try
        {
            return Invoke(locator, "ConnectServer", ".", wmiNamespace);
        }
        finally
        {
            Release(locator);
        }
    }

    private static object? Invoke(object target, string method, params object[] arguments) =>
        target.GetType().InvokeMember(
            method, BindingFlags.InvokeMethod, null, target, arguments);

    private static object? Property(object target, string name)
    {
        try
        {
            return target.GetType().InvokeMember(
                name, BindingFlags.GetProperty, null, target, null);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            // One property a driver did not fill in costs that
            // property, never the instance.
            return null;
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.FinalReleaseComObject(comObject);
        }
    }
}

/// <summary>
/// One slow enumeration, cached: the displays, the pinned taskbar,
/// the audio endpoints, a hardware monitor's sensors. The core
/// sampler's cadence is untouched by any of this — CPU, GPU, network
/// and processes are read exactly as continuously as before — but a
/// state poll every second must not hammer DDC/CI over a monitor
/// cable or re-resolve every pinned shortcut, so these new readings
/// are taken at most once in their window and thrown away the moment
/// a change is made through them. A reading that fails whole is
/// cached as its failure for the same window, so a broken driver is
/// asked once in a while rather than once a second, and no failure
/// here can blank the state around it: the caller gets null for its
/// own field alone.
/// </summary>
internal sealed class CachedReading<T>(TimeSpan window, Func<T?> read)
    where T : class
{
    private readonly object _gate = new();
    private T? _value;
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    public T? Get()
    {
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow - _readAt < window)
            {
                return _value;
            }

            _readAt = DateTimeOffset.UtcNow;
            try
            {
                _value = read();
            }
            catch (Exception)
            {
                // The whole boundary: a driver, a COM server or a
                // shortcut that throws something nobody listed costs
                // this reading alone, never the poll.
                _value = null;
            }

            return _value;
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _readAt = DateTimeOffset.MinValue;
            _value = null;
        }
    }
}
