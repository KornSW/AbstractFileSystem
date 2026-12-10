using System.Collections.Generic;

namespace System.IO.Abstraction.Explorer.Ssh {

  /// <summary>
  /// Tracks sessions and failed logins per client IP: limits the number of (concurrent) sessions,
  /// delays repeated failures (exponential back-off) and bans IPs temporarily after too many failures.
  /// Thread safe.
  /// </summary>
  public class AfsSshConnectionGuard {

    private static readonly TimeSpan _FailureWindow = TimeSpan.FromMinutes(15);
    private const int _MaxBackoffMilliseconds = 8000;

    private int _MaxSessions;
    private int _MaxSessionsPerIp;
    private int _BanAfterFailures;
    private TimeSpan _BanDuration;
    private Func<DateTime> _UtcNow;

    private object _SyncRoot = new object();
    private int _TotalSessions = 0;
    private Dictionary<string, int> _SessionsPerIp = new Dictionary<string, int>(StringComparer.Ordinal);
    private Dictionary<string, List<DateTime>> _FailuresPerIp = new Dictionary<string, List<DateTime>>(StringComparer.Ordinal);
    private Dictionary<string, DateTime> _BannedUntil = new Dictionary<string, DateTime>(StringComparer.Ordinal);

    public AfsSshConnectionGuard(AfsSshServiceSettings settings) : this(settings, null) {
    }

    /// <summary>
    /// Creates the guard.
    /// </summary>
    /// <param name="settings">The limits.</param>
    /// <param name="utcNow">Clock (null: DateTime.UtcNow, can be replaced within tests).</param>
    public AfsSshConnectionGuard(AfsSshServiceSettings settings, Func<DateTime> utcNow) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      _MaxSessions = Math.Max(1, settings.MaxSessions);
      _MaxSessionsPerIp = Math.Max(1, settings.MaxSessionsPerIp);
      _BanAfterFailures = Math.Max(1, settings.BanAfterFailures);
      _BanDuration = TimeSpan.FromMinutes(Math.Max(1, settings.BanMinutes));

      if (utcNow == null) {
        _UtcNow = () => DateTime.UtcNow;
      }
      else {
        _UtcNow = utcNow;
      }

    }

    /// <summary>
    /// Tries to register a new connection. Returns false (and registers nothing), if the IP is banned
    /// or a session limit is reached. A successful call must be followed by ReleaseConnection.
    /// </summary>
    public bool TryAcquireConnection(string clientIp, out string rejectReason) {

      lock (_SyncRoot) {

        if (this.IsBannedInternal(clientIp)) {
          rejectReason = "banned";
          return false;
        }

        if (_TotalSessions >= _MaxSessions) {
          rejectReason = "max sessions reached";
          return false;
        }

        int sessionsOfIp;
        _SessionsPerIp.TryGetValue(clientIp, out sessionsOfIp);
        if (sessionsOfIp >= _MaxSessionsPerIp) {
          rejectReason = "max sessions per ip reached";
          return false;
        }

        _TotalSessions++;
        _SessionsPerIp[clientIp] = sessionsOfIp + 1;

        rejectReason = string.Empty;
        return true;
      }

    }

    /// <summary>
    /// Unregisters a connection, which has been registered by TryAcquireConnection.
    /// </summary>
    public void ReleaseConnection(string clientIp) {

      lock (_SyncRoot) {

        int sessionsOfIp;
        if (_SessionsPerIp.TryGetValue(clientIp, out sessionsOfIp)) {

          if (sessionsOfIp <= 1) {
            _SessionsPerIp.Remove(clientIp);
          }
          else {
            _SessionsPerIp[clientIp] = sessionsOfIp - 1;
          }

          _TotalSessions--;

        }

      }

    }

    /// <summary>
    /// Returns true, if the IP is banned currently.
    /// </summary>
    public bool IsBanned(string clientIp) {

      lock (_SyncRoot) {
        return this.IsBannedInternal(clientIp);
      }

    }

    /// <summary>
    /// Registers a failed login and returns the delay, which should be applied before the
    /// failure is reported to the client (exponential back-off). Bans the IP, if the threshold is reached.
    /// </summary>
    public TimeSpan RegisterFailure(string clientIp) {

      lock (_SyncRoot) {

        DateTime now = _UtcNow.Invoke();

        List<DateTime> failures;
        if (!_FailuresPerIp.TryGetValue(clientIp, out failures)) {
          failures = new List<DateTime>();
          _FailuresPerIp[clientIp] = failures;
        }

        failures.RemoveAll((DateTime t) => t < now - _FailureWindow);
        failures.Add(now);

        if (failures.Count >= _BanAfterFailures) {
          _BannedUntil[clientIp] = now + _BanDuration;
          failures.Clear();
        }

        int exponent = Math.Min(failures.Count, 10);
        int delayMilliseconds = Math.Min(_MaxBackoffMilliseconds, 250 * (1 << Math.Max(0, exponent - 1)));

        return TimeSpan.FromMilliseconds(delayMilliseconds);
      }

    }

    /// <summary>
    /// Resets the failure counter of the IP after a successful login.
    /// </summary>
    public void RegisterSuccess(string clientIp) {

      lock (_SyncRoot) {
        _FailuresPerIp.Remove(clientIp);
      }

    }

    /// <summary>
    /// The number of currently registered connections.
    /// </summary>
    public int TotalSessions {
      get {
        lock (_SyncRoot) {
          return _TotalSessions;
        }
      }
    }

    private bool IsBannedInternal(string clientIp) {

      DateTime bannedUntil;
      if (!_BannedUntil.TryGetValue(clientIp, out bannedUntil)) {
        return false;
      }

      if (bannedUntil <= _UtcNow.Invoke()) {
        _BannedUntil.Remove(clientIp);
        return false;
      }

      return true;
    }

  }

}
