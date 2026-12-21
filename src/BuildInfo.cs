// Version - GitHub Actions overwrites this file with the release version (VERSION file + build count, e.g. 1.0.3).
// 0.0.0 = a local development build.
using System.Reflection;

[assembly: AssemblyTitle("dl")]
[assembly: AssemblyDescription("dl - downloads with aria2: a queue, a drop shelf and a progress window")]
[assembly: AssemblyProduct("dl")]
[assembly: AssemblyCompany("MikeLBN")]
[assembly: AssemblyVersion("0.0.0")]
[assembly: AssemblyFileVersion("0.0.0")]

namespace Dl
{
    public static class BuildInfo
    {
        public const string Version = "0.0.0";
    }
}
