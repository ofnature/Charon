using System;
using Charon.Services.Game;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Charon.Ipc;

/// <summary>
/// Reports for Styx, the companion app, which passes them on to Discord when it is set up for it. Any
/// plugin of the suite may hand one over; the character it is about is whoever is logged in here.
///
/// | Charon.Styx.Report | Func&lt;string source, string text, bool&gt; | one sentence (e.g. "finished farming poetics"); true = handed to Styx |
///
/// The text is ONE short line about the character (it is cut at 300 characters, line breaks become
/// spaces); the character's name is added by Styx, so do not repeat it. The same sentence from the same
/// source within a minute, and anything past 10 reports in 10 minutes, is refused (false) - a plugin in
/// a loop must not flood a channel. No execute switch: a report moves nothing.
///
/// Charon also LISTENS to SealBreaker's own messages (SealBreaker.FarmStopped, SealBreaker.FcRankMilestoneReached),
/// so SealBreaker needs no change to be reported. Contract rule: EXTEND-ONLY.
/// </summary>
public sealed class StyxReportIpc : IDisposable
{
    private readonly ICallGateProvider<string, string, bool> _report;
    private readonly ICallGateSubscriber<string, object> _sealBreakerStopped;
    private readonly ICallGateSubscriber<int, object> _sealBreakerFcRank;
    private readonly AutoLoginService _autoLogin;
    private readonly IPluginLog _log;

    public StyxReportIpc(IDalamudPluginInterface pluginInterface, AutoLoginService autoLogin, IPluginLog log)
    {
        _autoLogin = autoLogin;
        _log = log;

        _report = pluginInterface.GetIpcProvider<string, string, bool>("Charon.Styx.Report");
        _report.RegisterFunc(Report);

        _sealBreakerStopped = pluginInterface.GetIpcSubscriber<string, object>("SealBreaker.FarmStopped");
        _sealBreakerStopped.Subscribe(OnSealBreakerStopped);
        _sealBreakerFcRank = pluginInterface.GetIpcSubscriber<int, object>("SealBreaker.FcRankMilestoneReached");
        _sealBreakerFcRank.Subscribe(OnSealBreakerFcRank);
    }

    private bool Report(string source, string text)
    {
        var sent = _autoLogin.Styx.Report(_autoLogin.RunContentId, _autoLogin.RunName, source, text);
        _log.Debug("[Styx] report from {0}: {1}", source, sent ? "handed to Styx" : "refused");
        return sent;
    }

    private void OnSealBreakerStopped(string reason) =>
        Report("SealBreaker", FarmStoppedText(reason));

    private void OnSealBreakerFcRank(int rank) =>
        Report("SealBreaker", $"the free company reached rank {rank}");

    /// <summary>The line a SealBreaker farm stop becomes (shared with the Debug page's test button).</summary>
    public static string FarmStoppedText(string reason) => $"farm stopped: {reason.TrimEnd('.')}";

    public void Dispose()
    {
        _report.UnregisterFunc();
        _sealBreakerStopped.Unsubscribe(OnSealBreakerStopped);
        _sealBreakerFcRank.Unsubscribe(OnSealBreakerFcRank);
    }
}
