using System.Reflection;
using System.Text;

namespace YoutubeDownloader.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class FactAttribute : Attribute
{
}

public sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message)
    {
    }
}

public static class Assert
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
        {
            throw new AssertionException(message ?? "Expected true, but was false.");
        }
    }

    public static void False(bool condition, string? message = null)
    {
        if (condition)
        {
            throw new AssertionException(message ?? "Expected false, but was true.");
        }
    }

    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new AssertionException($"{message ?? "Values differ."} Expected: <{Format(expected)}>, actual: <{Format(actual)}>.");
        }
    }

    public static void NotEqual<T>(T unexpected, T actual, string? message = null)
    {
        if (EqualityComparer<T>.Default.Equals(unexpected, actual))
        {
            throw new AssertionException($"{message ?? "Values should differ."} Both are <{Format(actual)}>.");
        }
    }

    public static void Contains(string expectedPart, string actual, string? message = null)
    {
        if (actual is null || !actual.Contains(expectedPart, StringComparison.Ordinal))
        {
            throw new AssertionException($"{message ?? "Substring not found."} Expected to find <{expectedPart}> in <{actual}>.");
        }
    }

    public static void NotContains(string unexpectedPart, string actual, string? message = null)
    {
        if (actual is not null && actual.Contains(unexpectedPart, StringComparison.Ordinal))
        {
            throw new AssertionException($"{message ?? "Unexpected substring found."} <{unexpectedPart}> must not be in <{actual}>.");
        }
    }

    public static void Contains<T>(T expectedItem, IEnumerable<T> items, string? message = null)
    {
        if (!items.Contains(expectedItem))
        {
            throw new AssertionException($"{message ?? "Item not found."} <{Format(expectedItem)}> is missing.");
        }
    }

    public static void DoesNotContain<T>(T unexpectedItem, IEnumerable<T> items, string? message = null)
    {
        if (items.Contains(unexpectedItem))
        {
            throw new AssertionException($"{message ?? "Unexpected item found."} <{Format(unexpectedItem)}> must not be present.");
        }
    }

    public static void NotContains<T>(T unexpectedItem, IEnumerable<T> items, string? message = null) =>
        DoesNotContain(unexpectedItem, items, message);

    public static TException Throws<TException>(Action action, string? message = null) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new AssertionException($"{message ?? "Unexpected exception type."} Expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }

        throw new AssertionException(message ?? $"Expected {typeof(TException).Name}, but no exception was thrown.");
    }

    private static string Format(object? value) =>
        value switch
        {
            null => "null",
            string s => s,
            System.Collections.IEnumerable e => "[" + string.Join(", ", e.Cast<object?>().Select(Format)) + "]",
            _ => value.ToString() ?? "",
        };
}

public static class TestRunner
{
    public static int Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var filter = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        var methods = Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => t.IsClass && t.IsAbstract && t.IsSealed)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<FactAttribute>() is not null)
            .Where(m => filter is null || (m.DeclaringType?.Name + "." + m.Name).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.DeclaringType?.Name, StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .ToList();

        var passed = 0;
        var failed = 0;
        foreach (var method in methods)
        {
            var name = $"{method.DeclaringType?.Name}.{method.Name}";
            try
            {
                var result = method.Invoke(null, null);
                if (result is Task task)
                {
                    task.GetAwaiter().GetResult();
                }

                passed++;
                Console.WriteLine($"  PASS  {name}");
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : ex;
                failed++;
                Console.WriteLine($"  FAIL  {name}");
                Console.WriteLine("        " + inner.Message.Replace("\n", "\n        "));
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Tests: {passed + failed}, passed: {passed}, failed: {failed}");
        return failed == 0 ? 0 : 1;
    }
}
