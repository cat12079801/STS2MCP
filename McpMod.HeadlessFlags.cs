using System;

namespace STS2_MCP;

public static partial class McpMod
{
    private static bool _headlessCombat { get; set; }
    private static bool _headlessSelecting { get; set; }
    private static Action<Action>? _headlessDispatch { get; set; }
    private static HeadlessRunView? _headlessRun { get; set; }
}
