using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CampusNetGuard
{
    internal sealed partial class MainForm
    {
        private enum Operation { Check, Recover, Refresh, Logout }
        private CancellationTokenSource _operation;
        private Operation _operationKind;
        private bool _suspended;
        private bool _confirming;
        private PortalState _state;
        private DateTime _sleepUntil;
        private readonly RetryPolicy _retry = new RetryPolicy();

        private bool AutoRecover { get { return _cfg.GuardEnabled && _cfg.AutoRecoverOnDrop; } }
        private bool Sleeping { get { return _sleepUntil > DateTime.UtcNow; } }

        private void CancelWork()
        {
            if (_operation != null) _operation.Cancel();
            if (_quickCheckTimer != null) _quickCheckTimer.Stop();
            _quickCheckReason = "";
            _retry.Reset();
            _sleepUntil = DateTime.MinValue;
        }

        private void PauseGuard()
        {
            _cfg.GuardEnabled = false;
            CancelWork();
            _kickTracker.Reset();
            ConfigStore.Save(_cfg);
            UpdateGuardButtonVisual();
            SetStatus(_isCurrentlyOnline ? "校园网在线" : "守护已暂停",
                _isCurrentlyOnline ? _lastOnlineSubInfo : StateLabel(), _isCurrentlyOnline ? OkGreen : IdleGray);
            UpdateSessionInfo();
            AppendLog("已暂停守护。");
        }

        private void RequestLogout()
        {
            if (!_isCurrentlyOnline || _isBusy || _confirming) return;
            _confirming = true;
            try
            {
                if (!ShowConfirm("确认注销", "确定注销校园网并暂停自动守护？",
                    "下线后不会自动重登，如需恢复请手动开启守护。", "确认注销")) return;
                PauseGuard();
                RunNetworkAsync(Operation.Logout, "手动注销");
            }
            finally { _confirming = false; }
        }

        private void ChangeNetwork(string reason, bool suspend)
        {
            if (_exiting) return;
            _suspended = suspend;
            CancelWork();
            _kickTracker.Reset();
            DrComClient.ClearSubnetCache();
            Observe(PortalState.Unknown, false);
            _stats.Save(true);
            SetStatus(suspend ? "系统休眠" : "等待网络就绪", "", IdleGray);
            if (!suspend && (_cfg.GuardEnabled || Visible))
            {
                _quickCheckReason = reason;
                _quickCheckTimer.Start();
            }
        }

        private void Observe(PortalState state, bool unexpected)
        {
            _state = state;
            _stats.Observe(DateTime.Now, state, unexpected);
            if (state != PortalState.Online) MarkSessionOffline();
        }

        private void ScheduleRetry(string message)
        {
            if (!AutoRecover)
            {
                SetStatus("操作未完成", message, WarnAmber);
                AppendLog(message);
                return;
            }
            int delay = _retry.Fail(DateTime.UtcNow);
            string next = delay == 300 ? "5 分钟" : delay + " 秒";
            string label = _state == PortalState.Unreachable ? "网关暂不可达" : "重登失败";
            if (delay == 300 && _state == PortalState.Unreachable)
            {
                _sleepUntil = _retry.DueUtc;
                label = "守护休眠中";
            }
            SetStatus(label, next + "后重试", WarnAmber);
            AppendLog(message + "，" + next + "后重试。");
        }

        private void Unconfirmed(PortalStatus st, bool manual)
        {
            Observe(st.State, false);
            if (st.State == PortalState.Unknown)
            {
                _retry.Reset();
                _sleepUntil = DateTime.UtcNow.AddMinutes(5);
                SetStatus("未识别到校园网", _cfg.GuardEnabled ? "守护休眠中，切网后重新检测" : "状态未知", IdleGray);
                AppendLog(st.ErrorMessage + "，已跳过认证。");
            }
            else if (AutoRecover && !manual)
            {
                ScheduleRetry(st.ErrorMessage);
            }
            else
            {
                SetStatus("网关暂不可达", "稍后再检测", WarnAmber);
                AppendLog(st.ErrorMessage);
            }
        }

        private bool CheckConflict(DeviceProfile profile)
        {
            RapidKickEvaluation ev = _kickTracker.EvaluateOfflineDuringGuard(DateTime.UtcNow, _cfg.CheckIntervalSeconds);
            if (!ev.IsRapidKick) return false;
            string detail = string.Format("登录 {0} 秒后掉线，疑似设备冲突（{1}/{2}）。",
                ev.ElapsedSeconds, ev.Count, ev.MaxCount);
            if (ev.ShouldFuse)
            {
                PauseGuard();
                SetStatus("设备冲突保护", "连续 5 次短时掉线，已暂停", BrandRed);
            }
            AppendLog(detail);
            ShowTrayTip(ev.ShouldFuse ? "已停止自动登录" : "疑似设备冲突", detail,
                ev.ShouldFuse ? ToolTipIcon.Error : ToolTipIcon.Warning);
            ShowConflictAlert(ev, profile);
            return ev.ShouldFuse;
        }

        private void TriggerCheckAsync(bool loginIfOffline, bool silentWhenOnline, string reason = null)
        {
            RunNetworkAsync(loginIfOffline && AutoRecover ? Operation.Recover : Operation.Check,
                string.IsNullOrEmpty(reason) ? "断网自动恢复" : reason, silentWhenOnline);
        }

        private void TriggerRefreshNowAsync(string reason)
        {
            RunNetworkAsync(Operation.Refresh, reason);
        }

        // 同一时刻只运行一项网络操作。界面、统计和守护策略均由 UI 线程更新。
        private async void RunNetworkAsync(Operation kind, string scene, bool silent = false)
        {
            if (_exiting || _isBusy || _suspended || (_confirming && kind != Operation.Logout)) return;
            bool recover = kind == Operation.Recover;
            bool refresh = kind == Operation.Refresh;
            bool logout = kind == Operation.Logout;
            bool manualCheck = kind == Operation.Check;
            string user = _cfg.Username;
            string pass = recover || refresh ? ConfigStore.DecryptPassword(_cfg.PasswordEncrypted) : "";
            DeviceProfile profile = DeviceProfile.FromId(_cfg.DeviceType);
            if (refresh && (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)))
            {
                AppendLog("未保存账号密码，已跳过刷新。");
                return;
            }
            _operationKind = kind;
            _operation = new CancellationTokenSource();
            CancellationToken token = _operation.Token;
            var client = new DrComClient(_cfg.PortalHost, _cfg.PortalPort, token);
            _isBusy = true;
            if (!manualCheck || !AutoRecover) _lastDropCheckUtc = DateTime.UtcNow;
            UpdateLogoutButtonState();
            if (!silent) SetStatus(logout ? "正在注销" : refresh ? "正在刷新" : "正在检测",
                scene == "断网自动恢复" ? "" : scene, WarnAmber);
            try
            {
                PortalStatus st = await Task.Run(() => client.CheckStatus(recover || refresh), token);
                token.ThrowIfCancellationRequested();
                if (!st.IsCampus)
                {
                    Unconfirmed(st, manualCheck);
                    return;
                }
                _sleepUntil = DateTime.MinValue;
                PortalState previousState = _state;
                if (!manualCheck && previousState == PortalState.Unreachable) _retry.Reset();
                if (st.IsOnline)
                {
                    _retry.Reset();
                    _consecutiveCredErrors = 0;
                    _kickTracker.OnOnlineObserved(DateTime.UtcNow, _cfg.CheckIntervalSeconds);
                    Observe(PortalState.Online, false);
                    _lastOnlineSubInfo = string.IsNullOrEmpty(st.ClientIp) ? profile.ShortName : "IP: " + st.ClientIp + " · " + profile.ShortName;
                    SyncSessionOnOnline(st);
                    if (!refresh && !logout)
                    {
                        SetStatus(_cfg.GuardEnabled ? "在线 · 守护中" : "校园网在线", _lastOnlineSubInfo, OkGreen);
                        string onlineLog = CampusNetwork.OnlineLogMessage(previousState, silent);
                        if (!string.IsNullOrEmpty(onlineLog)) AppendLog(onlineLog);
                        return;
                    }

                    token.ThrowIfCancellationRequested();
                    AuthResult lo = await Task.Run(() => client.Logout(user, st), token);
                    token.ThrowIfCancellationRequested();
                    AppendLog("注销结果：" + lo.Message);
                    if (lo.Success)
                    {
                        Observe(PortalState.Offline, false);
                        _kickTracker.Reset();
                    }
                    if (logout)
                    {
                        if (lo.Success)
                        {
                            SetStatus("已注销 · 守护已暂停", "离线", IdleGray);
                        }
                        else
                        {
                            SetStatus("仍在线 · 守护已暂停", _lastOnlineSubInfo, WarnAmber);
                        }
                        return;
                    }
                    // Logout 已内置等待与复核，刷新重登只需短暂间隔即可重新检测登录
                    await Task.Delay(1500, token);
                    token.ThrowIfCancellationRequested();
                    st = await Task.Run(() => client.CheckStatus(true), token);
                    token.ThrowIfCancellationRequested();
                    if (!st.IsCampus)
                    {
                        Unconfirmed(st, false);
                        return;
                    }
                    if (st.IsOnline)
                    {
                        Observe(PortalState.Online, false);
                        SyncSessionOnOnline(st);
                        SetStatus("校园网仍在线", "旧会话未释放，已跳过登录", WarnAmber);
                        AppendLog("仍检测到在线会话，未重复提交登录。");
                        return;
                    }
                }

                Observe(st.State, !logout && !refresh);
                if (logout || manualCheck || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                {
                    SetStatus("校园网已离线", _cfg.GuardEnabled ? "未登录" : "守护已暂停", BrandRed);
                    if (!silent) AppendLog("检测结果：校园网已离线。");
                    return;
                }
                if (!st.IsOffline || (recover && (!AutoRecover || CheckConflict(profile)))) return;
                token.ThrowIfCancellationRequested();
                SetStatus("正在登录", scene, WarnAmber);
                AppendLog(scene + "，已确认校园网离线，正在登录。");
                if (recover) _stats.BeginReconnect(DateTime.Now);
                AuthResult result = await Task.Run(() => client.Login(user, pass, st, profile), token);
                token.ThrowIfCancellationRequested();
                if (result.Success)
                {
                    _retry.Reset();
                    if (recover) _stats.Reconnected(DateTime.Now);
                    Observe(PortalState.Online, false);
                    _lastOnlineSubInfo = profile.ShortName;
                    HandleAuthResult(result, scene, profile);
                }
                else if (result.IsCredentialError && ++_consecutiveCredErrors >= 2)
                {
                    string diag = string.IsNullOrEmpty(result.ParamSummary) ? "" : "（" + result.ParamSummary + "）";
                    AppendLog(scene + "被拒绝：" + result.Message + diag);
                    PauseGuard();
                    if (result.LooksLikePasswordError)
                    {
                        SetStatus("认证异常，已暂停", "请核对学号和密码", BrandRed);
                        AppendLog("连续两次认证被拒绝，已暂停自动重试，请核对学号和密码。");
                        ShowTrayTip("防锁号保护", "请核对校园网账号和密码。", ToolTipIcon.Warning);
                    }
                    else
                    {
                        SetStatus("认证被拒绝，已暂停", result.Message, BrandRed);
                        AppendLog("连续两次被网关拒绝，已暂停自动重试，请检查网络接入或稍后重试。");
                        ShowTrayTip("认证被拒绝", "连续两次被网关拒绝：" + result.Message, ToolTipIcon.Warning);
                    }
                }
                else
                {
                    string diag = string.IsNullOrEmpty(result.ParamSummary) ? "" : "（" + result.ParamSummary + "）";
                    ScheduleRetry(scene + "失败：" + result.Message + diag);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    Observe(PortalState.Unknown, false);
                    SetStatus("检测异常", "已停止本次操作", WarnAmber);
                    AppendLog("操作异常：" + ex.GetType().Name);
                }
            }
            finally
            {
                _operation.Dispose();
                _operation = null;
                _isBusy = false;
                if (!_exiting)
                {
                    if (!manualCheck || !AutoRecover) _lastDropCheckUtc = DateTime.UtcNow;
                    _stats.Save(!manualCheck && (refresh || logout || recover));
                    UpdateLogoutButtonState();
                    UpdateSessionInfo();
                    RefreshDashboard();
                    if (scene == "立即检测" && !Visible && !token.IsCancellationRequested)
                        ShowTrayTip("检测结果", StateLabel(), ToolTipIcon.Info);
                }
            }
        }
    }
}
