using System.Runtime.CompilerServices;
using Sub = JoinFS.Substitution;

namespace JoinFS.Tests
{
    /// <summary>
    /// The automatic defaults are chosen in the background in the app. The tests choose them inside InvalidateDefaults, so a test can read them
    /// right after it changed the model list; DefaultsBackgroundTests switch that off per instance.
    /// </summary>
    static class DefaultsInlineForTests
    {
        [ModuleInitializer]
        internal static void Enable() => Sub.PickDefaultsInlineByDefault = true;
    }
}
