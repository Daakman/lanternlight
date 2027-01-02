using Godot;
using System;

/// <summary>Exact-value assertions for the Renderer Godot suite.</summary>
static class RendererAssert
{
    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    public static void Near(float expected, float actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.001f)
            throw new InvalidOperationException($"{what}: expected {expected}, got {actual}");
    }

    public static void Vec(float x, float y, Vector2 actual, string what)
    {
        Near(x, actual.X, what + ".X");
        Near(y, actual.Y, what + ".Y");
    }
}
