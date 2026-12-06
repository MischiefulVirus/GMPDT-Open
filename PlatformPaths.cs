using System;
using System.IO;

namespace PaintClone
{
    internal static class PlatformPaths
    {
        internal static string Pictures
        {
            get
            {
                string folder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.Create);
                return string.IsNullOrEmpty(folder) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : folder;
            }
        }
    }
}
