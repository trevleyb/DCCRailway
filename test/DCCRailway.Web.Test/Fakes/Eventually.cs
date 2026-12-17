using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework.Internal;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>
/// Waits for an assertion to hold across renders. bUnit's WaitForAssertion retries by catching the failure, but NUnit 4 has
/// already recorded it against the test by then, so a first try that fails fails the test. Here each try runs in an isolated
/// NUnit context; the assertion runs once more for real at the end, so a timeout reports its own message.
/// </summary>
public static class EventuallyExtensions {
    public static void Eventually<T>(this IRenderedComponent<T> cut, Action assertion, TimeSpan timeout) where T : IComponent {
        try {
            cut.WaitForState(() => Holds(assertion), timeout);
        } catch (Bunit.Extensions.WaitForHelpers.WaitForFailedException) {
            // reported below
        }
        assertion();
    }

    /// <summary>
    /// Fires a DOM event, again if a render (an event from the fake railway, say) replaced the element's handler between finding
    /// it and firing.
    /// </summary>
    public static void Act(Action fire) {
        for (var attempt = 0; ; attempt++) {
            try {
                fire();
                return;
            } catch (Bunit.Rendering.UnknownEventHandlerIdException) when (attempt < 50) {
                Thread.Sleep(10);
            }
        }
    }

    private static bool Holds(Action assertion) {
        using var isolated = new TestExecutionContext.IsolatedContext();
        try {
            assertion();
            return true;
        } catch (Exception) {
            return false;
        }
    }
}
