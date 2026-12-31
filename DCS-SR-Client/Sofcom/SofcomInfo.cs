using System;
using System.IO;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

public static class SofcomInfo
{
    // Read by publish-sofcom.ps1 to name the installer: change it for every version given to the unit
    public const string Version = "0.11.0";

    public static string UninstallerPath { get; } =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "unins000.exe");

    public static string Text => $"Version {Version}, faite à partir de SRS {UpdaterChecker.VERSION}";
}
