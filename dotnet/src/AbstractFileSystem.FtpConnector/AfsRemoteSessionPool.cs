using System.Collections.Generic;
using System.Threading;

namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// Limits and reuses the sessions to one remote server (max. 'MaxConnections' parallel sessions,
  /// idle sessions are closed after a while). Thread safe.
  /// </summary>
  public class AfsRemoteSessionPool : IDisposable {

    private class IdleSession {

      private IAfsRemoteFileSession _Session;
      private DateTime _IdleSinceUtc;

      public IdleSession(IAfsRemoteFileSession session) {
        _Session = session;
        _IdleSinceUtc = DateTime.UtcNow;
      }

      public IAfsRemoteFileSession Session {
        get {
          return _Session;
        }
      }

      public DateTime IdleSinceUtc {
        get {
          return _IdleSinceUtc;
        }
      }

    }

    private static readonly TimeSpan _MaxIdleTime = TimeSpan.FromMinutes(2);

    private Func<IAfsRemoteFileSession> _SessionFactory;
    private SemaphoreSlim _Slots;
    private TimeSpan _LeaseTimeout;
    private Stack<IdleSession> _IdleSessions = new Stack<IdleSession>();
    private object _SyncRoot = new object();
    private bool _IsDisposed = false;

    /// <summary>
    /// Creates the pool.
    /// </summary>
    /// <param name="sessionFactory">Creates and connects a new session (throws on failure).</param>
    /// <param name="maxConnections">Maximum number of parallel sessions.</param>
    /// <param name="leaseTimeout">How long a caller waits for a free session.</param>
    public AfsRemoteSessionPool(Func<IAfsRemoteFileSession> sessionFactory, int maxConnections, TimeSpan leaseTimeout) {

      if (sessionFactory == null) {
        throw new ArgumentNullException(nameof(sessionFactory));
      }

      if (maxConnections < 1) {
        maxConnections = 1;
      }

      _SessionFactory = sessionFactory;
      _Slots = new SemaphoreSlim(maxConnections, maxConnections);
      _LeaseTimeout = leaseTimeout;
    }

    /// <summary>
    /// Leases a session exclusively (must be returned via 'Return').
    /// </summary>
    public IAfsRemoteFileSession Lease() {

      if (_IsDisposed) {
        throw new ObjectDisposedException(nameof(AfsRemoteSessionPool));
      }

      if (!_Slots.Wait(_LeaseTimeout)) {
        throw new TimeoutException("All connections to the remote server are busy.");
      }

      try {

        IAfsRemoteFileSession idleSession = this.TakeIdleSession();
        if (idleSession != null) {
          return idleSession;
        }

        return this.CreateSession();

      }
      catch {
        _Slots.Release();
        throw;
      }

    }

    /// <summary>
    /// Returns a leased session. Broken sessions are closed instead of being reused.
    /// </summary>
    public void Return(IAfsRemoteFileSession session, bool isReusable) {

      if (session == null) {
        return;
      }

      bool keep = (isReusable && !_IsDisposed && session.IsConnected);

      if (keep) {
        lock (_SyncRoot) {
          _IdleSessions.Push(new IdleSession(session));
        }
      }
      else {
        DisposeQuietly(session);
      }

      _Slots.Release();
    }

    /// <summary>
    /// Executes an action with a leased session. If the session turns out to be broken (e.g. closed by the server
    /// after an idle time), the action is retried once with a new session.
    /// </summary>
    public T Execute<T>(Func<IAfsRemoteFileSession, T> action) {

      for (int attempt = 1; ; attempt++) {

        IAfsRemoteFileSession session = this.Lease();
        bool isReusable = false;

        try {

          T result = action.Invoke(session);
          isReusable = true;

          return result;

        }
        catch (Exception) when (attempt == 1 && !session.IsConnected) {
          // the connection was lost -> retry once with a fresh session
        }
        catch (Exception) {
          isReusable = session.IsConnected;
          throw;
        }
        finally {
          this.Return(session, isReusable);
        }

      }

    }

    /// <summary>
    /// Executes an action with a leased session (see 'Execute&lt;T&gt;').
    /// </summary>
    public void Execute(Action<IAfsRemoteFileSession> action) {

      this.Execute<bool>((IAfsRemoteFileSession session) => {
        action.Invoke(session);
        return true;
      });

    }

    private IAfsRemoteFileSession TakeIdleSession() {

      List<IAfsRemoteFileSession> expired = new List<IAfsRemoteFileSession>();
      IAfsRemoteFileSession result = null;

      lock (_SyncRoot) {

        while (_IdleSessions.Count > 0) {

          IdleSession candidate = _IdleSessions.Pop();
          bool isExpired = (DateTime.UtcNow - candidate.IdleSinceUtc > _MaxIdleTime);

          if (isExpired || !candidate.Session.IsConnected) {
            expired.Add(candidate.Session);
          }
          else {
            result = candidate.Session;
            break;
          }

        }

      }

      foreach (IAfsRemoteFileSession session in expired) {
        DisposeQuietly(session);
      }

      return result;
    }

    private IAfsRemoteFileSession CreateSession() {

      try {
        return _SessionFactory.Invoke();
      }
      catch (AfsRemoteConnectionException) {
        throw;
      }
      catch (UnauthorizedAccessException) {
        throw;
      }
      catch (Exception ex) {
        throw new AfsRemoteConnectionException("The connection to the remote server could not be established: " + ex.Message, ex);
      }

    }

    private static void DisposeQuietly(IAfsRemoteFileSession session) {

      try {
        session.Dispose();
      }
      catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is TimeoutException) {
        // closing a broken connection is best effort only
      }

    }

    /// <summary>
    /// Closes all idle sessions (leased sessions are closed when they are returned).
    /// </summary>
    public void Dispose() {

      List<IAfsRemoteFileSession> toClose = new List<IAfsRemoteFileSession>();

      lock (_SyncRoot) {

        _IsDisposed = true;
        while (_IdleSessions.Count > 0) {
          toClose.Add(_IdleSessions.Pop().Session);
        }

      }

      foreach (IAfsRemoteFileSession session in toClose) {
        DisposeQuietly(session);
      }

    }

  }

}
