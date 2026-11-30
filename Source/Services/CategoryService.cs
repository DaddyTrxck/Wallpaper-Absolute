using System;
using System.Collections.Generic;
using System.Linq;

namespace WallpaperStudio.Services
{
    internal static class CategoryService
    {
        // The official wallpaper taxonomy is intentionally limited to six broad categories.
        // Official labels are sourced from the SHA-256 keyed visual review catalog.
        // New personal imports default to Nature until the user organises them.
        private static readonly string[] Categories =
        {
            "Nature", "People", "Coding", "Gaming", "Places", "Animals"
        };

        public static string GetPersonalDefaultCategory() { return "Nature"; }

        public static IList<string> GetAvailableCategories(IEnumerable<string> values)
        {
            HashSet<string> found = new HashSet<string>(values ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return Categories.Where(found.Contains).ToList();
        }

        public static bool IsKnownCategory(string category)
        {
            return !string.IsNullOrWhiteSpace(category) && Categories.Contains(category, StringComparer.OrdinalIgnoreCase);
        }
    }
}
