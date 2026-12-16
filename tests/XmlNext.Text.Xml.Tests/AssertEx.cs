using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Assertions MSTest has no direct equivalent for (kept from the xUnit version of the tests).</summary>
internal static class AssertEx
{
    /// <summary>Asserts that <paramref name="value"/> is exactly of type <typeparamref name="T"/> (not a derived type) and returns it.</summary>
    public static T IsType<T>(object? value)
    {
        Assert.IsNotNull(value, $"Expected an instance of {typeof(T)}, but the value is null.");
        Assert.AreEqual(typeof(T), value.GetType(), "The value is not exactly of the expected type.");
        return (T)value;
    }

    /// <summary>Asserts that the sequence has exactly one item and returns it.</summary>
    public static T Single<T>(IEnumerable<T> items)
    {
        List<T> list = [.. items];
        Assert.HasCount(1, list, "Expected exactly one item.");
        return list[0];
    }
}
