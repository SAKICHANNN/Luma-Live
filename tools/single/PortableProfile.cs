namespace Luma;
internal static class PortableProfile {
    internal static string Root()=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
}
