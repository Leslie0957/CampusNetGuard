using System;

namespace CampusNetGuard
{
    internal sealed class RapidKickEvaluation
    {
        public bool IsRapidKick;
        public int Count;
        public int MaxCount;
        public int Remaining;
        public bool ShouldFuse;
        public int ElapsedSeconds;
    }

    internal sealed class RapidKickTracker
    {
        public const int MaxRapidKicks = 5;

        private readonly object _lock = new object();
        private bool _armed = false;
        private DateTime _lastLoginSuccessUtc = DateTime.MinValue;
        private int _rapidKickCount = 0;

        public static int ComputeWindowSeconds(int checkIntervalSeconds)
        {
            // 覆盖 30s~5min 检测周期下的同账号设备互踢，同时避免正常数小时/数天掉线误判
            return Math.Max(360, checkIntervalSeconds * 2 + 60);
        }

        public void Reset()
        {
            lock (_lock)
            {
                _armed = false;
                _lastLoginSuccessUtc = DateTime.MinValue;
                _rapidKickCount = 0;
            }
        }

        public void OnLoginSucceeded(DateTime utcNow)
        {
            lock (_lock)
            {
                _lastLoginSuccessUtc = utcNow;
                _armed = true;
            }
        }

        public void OnOnlineObserved(DateTime utcNow, int checkIntervalSeconds)
        {
            lock (_lock)
            {
                if (_rapidKickCount > 0 && _lastLoginSuccessUtc != DateTime.MinValue)
                {
                    int win = ComputeWindowSeconds(checkIntervalSeconds);
                    if ((utcNow - _lastLoginSuccessUtc).TotalSeconds > win)
                    {
                        _rapidKickCount = 0;
                    }
                }
            }
        }

        public RapidKickEvaluation EvaluateOfflineDuringGuard(DateTime utcNow, int checkIntervalSeconds)
        {
            RapidKickEvaluation ev = new RapidKickEvaluation();
            ev.MaxCount = MaxRapidKicks;
            lock (_lock)
            {
                if (!_armed || _lastLoginSuccessUtc == DateTime.MinValue)
                {
                    return ev;
                }

                // 消费本次成功登录的监测，防止重登失败重试时重复计次
                _armed = false;

                double elapsed = (utcNow - _lastLoginSuccessUtc).TotalSeconds;
                int win = ComputeWindowSeconds(checkIntervalSeconds);
                if (elapsed >= 0 && elapsed <= win)
                {
                    _rapidKickCount++;
                    ev.IsRapidKick = true;
                    ev.Count = _rapidKickCount;
                    ev.Remaining = Math.Max(0, MaxRapidKicks - _rapidKickCount);
                    ev.ShouldFuse = (_rapidKickCount >= MaxRapidKicks);
                    ev.ElapsedSeconds = Math.Max(1, (int)Math.Round(elapsed));
                }
                else
                {
                    _rapidKickCount = 0;
                }
            }
            return ev;
        }
    }
}
