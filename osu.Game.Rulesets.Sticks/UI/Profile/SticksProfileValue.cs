#nullable enable

using System;
using System.Linq;
using System.Reflection;
using osu.Game.Overlays.Profile.Header.Components;

namespace osu.Game.Rulesets.Sticks.UI.Profile
{
    /// <summary>
    /// Creates osu!'s profile value display. Its constructor took the size as a "big" bool up to 2026.1117.0 and takes
    /// a size enum after that, so no direct call compiles against both clients, and a call compiled against one fails
    /// on the other. The constructor is found at runtime instead.
    /// </summary>
    internal static class SticksProfileValue
    {
        /// <param name="big">The large size used for the headline numbers. Otherwise the client's own default size.</param>
        /// <param name="minimumWidth">The narrowest the display may be. Otherwise the client's own default.</param>
        public static ProfileValueDisplay Create(bool big = false, int? minimumWidth = null)
        {
            ConstructorInfo constructor = typeof(ProfileValueDisplay).GetConstructors()
                                                                     .OrderByDescending(candidate => candidate.GetParameters().Length)
                                                                     .First();

            object?[] arguments = constructor.GetParameters().Select(parameter =>
            {
                if (minimumWidth != null && parameter.ParameterType == typeof(int) && parameter.Name == "minimumWidth")
                    return minimumWidth.Value;

                if (big && parameter.ParameterType == typeof(bool))
                    return true;

                if (big && parameter.ParameterType.IsEnum && Enum.TryParse(parameter.ParameterType, "Large", out object? large))
                    return large;

                return parameter.HasDefaultValue ? parameter.DefaultValue : Activator.CreateInstance(parameter.ParameterType);
            }).ToArray();

            return (ProfileValueDisplay)constructor.Invoke(arguments);
        }
    }
}
