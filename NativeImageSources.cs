namespace FLImageScanner
{
    internal static class NativeImageSources
    {
        internal static void Report(string identity, string location, ScanReport report)
        {
            string description;
            switch (PluginIdentity.Name(identity))
            {
                case "zgameeditor visualizer":
                case "video visualizer":
                    description = "Can load layer images.";
                    break;
                case "fruity dance":
                    description = "Can load sprite sheets.";
                    break;
                case "dashboard":
                case "fruity dashboard":
                    description = "Can load images for custom controls.";
                    break;
                case "synthmaker":
                case "fl flowstone":
                case "flowstone":
                    description = "Can import bitmap assets into a schematic.";
                    break;
                default:
                    return;
            }
            report.Log("INFO", location + " / " + description + " Outside cleanup scope.");
        }
    }
}
