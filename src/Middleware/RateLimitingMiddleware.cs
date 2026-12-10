// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace FFmpegDotnetWrapper.Middleware
{
    /// <summary>
    /// Rate limiting policy configuration defining limits for different operation types.
    /// Supports per-user and global rate limiting with sliding window tracking.
    /// </summary>
    public class RateLimitPolicy
    {
        public const int DefaultMaxRequests = 10;
        public const int DefaultWindowSeconds = 60;
        public const bool DefaultPerUserLimit = true;
        public const string DefaultPolicyName = "default";

        /// <summary>Maximum number of operations allowed in the time window.</summary>
        public int MaxRequests { get; set; } = DefaultMaxRequests;

        /// <summary>Time window in seconds for counting requests.</summary>
        public int WindowSeconds { get; set; } = DefaultWindowSeconds;

        /// <summary>Whether to apply per-user limits in addition to global limits.</summary>
        public bool PerUserLimit { get; set; } = DefaultPerUserLimit;

        /// <summary>Identifier for this policy (e.g., "transcode", "watermark").</summary>
        public string PolicyName { get; set; } = DefaultPolicyName;

        public override string ToString()
        {
            return $"RateLimitPolicy {{ MaxRequests = {MaxRequests}, WindowSeconds = {WindowSeconds}, PerUserLimit = {PerUserLimit}, PolicyName = {PolicyName} }}";
        }
    }

    /// <summary>
    /// Rate limiter that tracks requests using a sliding window algorithm.
    /// Prevents abuse by limiting the number of operations per time window.
    /// Supports both global and per-tenant rate limits.
    /// </summary>
    public interface IRateLimiter
    {
        bool AllowRequest(string identifier, string policyName = "default");
        bool AllowRequest(string? userId, string? tenantId, string policyName = "default");
        RateLimitStatus GetStatus(string identifier, string policyName = "default");
        void Reset(string identifier, string policyName = "default");
        void ResetAll();
    }

    /// <summary>
    /// Represents the current status of rate limiting for a specific identifier.
    /// Includes remaining requests and reset time.
    /// </summary>
    public class RateLimitStatus
    {
        public bool IsAllowed { get; set; }
        public int RequestsMade { get; set; }
        public int MaxRequests { get; set; }
        public int RemainingRequests => Math.Max(0, MaxRequests - RequestsMade);
        public DateTime ResetTime { get; set; }
        public double SecondsUntilReset => Math.Max(0, (ResetTime - DateTime.UtcNow).TotalSeconds);

        /// <summary>
        /// Returns a culture-invariant string representing the current rate limit status.
        /// </summary>
        public override string ToString()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Remaining: {0}/{1}, Reset in: {2:F0}s",
                RemainingRequests, MaxRequests, SecondsUntilReset);
        }
    }

    /// <summary>
    /// In-memory sliding window rate limiter implementation.
    /// Maintains request history per identifier and enforces rate limit policies.
    /// </summary>
    public class SlidingWindowRateLimiter : IRateLimiter
    {
        private const int DefaultPolicyMaxRequests = 100;
        private const int DefaultPolicyWindowSeconds = 60;
        private const int TranscodePolicyMaxRequests = 5;
        private const int TranscodePolicyWindowSeconds = 3600;
        private const int WatermarkPolicyMaxRequests = 20;
        private const int WatermarkPolicyWindowSeconds = 3600;
        private const int MergePolicyMaxRequests = 10;
        private const int MergePolicyWindowSeconds = 3600;

        // Expired windows are swept once every SweepInterval calls to AllowRequest.
        internal const int SweepInterval = 256;

        private class RequestWindow
        {
            public Queue<DateTime> Timestamps { get; set; } = new();
            public DateTime WindowStart { get; set; }
            public string PolicyName { get; set; } = string.Empty;
        }

        private readonly Dictionary<string, RateLimitPolicy> _policies = new();
        private readonly Dictionary<string, RequestWindow> _windows = new();
        private readonly ILogger<SlidingWindowRateLimiter> _logger;
        private readonly object _lockObject = new();
        private int _callsSinceSweep;

        /// <summary>
        /// Number of windows currently held in memory, including expired ones not yet swept.
        /// </summary>
        internal int TrackedWindowCount
        {
            get
            {
                lock (_lockObject)
                {
                    return _windows.Count;
                }
            }
        }

        public SlidingWindowRateLimiter(ILogger<SlidingWindowRateLimiter> logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            // Register default policies
            RegisterPolicy(new RateLimitPolicy { PolicyName = RateLimitPolicy.DefaultPolicyName, MaxRequests = DefaultPolicyMaxRequests, WindowSeconds = DefaultPolicyWindowSeconds });
            RegisterPolicy(new RateLimitPolicy { PolicyName = "transcode", MaxRequests = TranscodePolicyMaxRequests, WindowSeconds = TranscodePolicyWindowSeconds });
            RegisterPolicy(new RateLimitPolicy { PolicyName = "watermark", MaxRequests = WatermarkPolicyMaxRequests, WindowSeconds = WatermarkPolicyWindowSeconds });
            RegisterPolicy(new RateLimitPolicy { PolicyName = "merge", MaxRequests = MergePolicyMaxRequests, WindowSeconds = MergePolicyWindowSeconds });
        }

        /// <summary>
        /// Registers a rate limit policy that can be applied to requests.
        /// Policies define max requests per time window.
        /// </summary>
        public void RegisterPolicy(RateLimitPolicy policy)
        {
            if (policy == null)
                throw new ArgumentNullException(nameof(policy));

            lock (_lockObject) // atomic update
            {
                _policies[policy.PolicyName] = policy;
            }
        }

        /// <summary>
        /// Checks if a request is allowed under the specified policy.
        /// Returns true if within rate limit, false if exceeded.
        /// </summary>
        public bool AllowRequest(string identifier, string policyName = "default")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
            ArgumentException.ThrowIfNullOrWhiteSpace(policyName);
            lock (_lockObject) // atomic update
            {
                if (!_policies.TryGetValue(policyName, out var policy))
                {
                    _logger.LogWarning("Unknown rate limit policy: {PolicyName}", policyName);
                    return true; // Allow if policy not found
                }

                var now = DateTime.UtcNow;
                SweepIfDue(now);

                var windowKey = $"{identifier}:{policyName}";
                var count = CountActive(windowKey, policy, now);
                if (count >= policy.MaxRequests)
                {
                    _logger.LogWarning(
                        "Rate limit exceeded for {Identifier} on policy {PolicyName} ({Count}/{Max})",
                        identifier,
                        policyName,
                        count,
                        policy.MaxRequests);

                    return false;
                }

                Record(windowKey, policy, now);
                return true;
            }
        }

        /// <summary>
        /// Checks rate limit for a user/tenant combination.
        /// The tenant window is checked first, then the per-user window when PerUserLimit is set,
        /// using the policy registered as "{policyName}:user". Timestamps are recorded only when every
        /// applicable window allows the request, so a denied request does not consume any quota.
        /// </summary>
        public bool AllowRequest(string? userId, string? tenantId, string policyName = "default")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(policyName);
            lock (_lockObject) // atomic update
            {
                if (!_policies.TryGetValue(policyName, out var policy))
                    return true;

                var now = DateTime.UtcNow;
                SweepIfDue(now);

                // Check tenant-level limit (global)
                var tenantId_safe = tenantId ?? "default";
                var checks = new List<(string Identifier, string WindowKey, RateLimitPolicy Policy)>
                {
                    (tenantId_safe, $"{tenantId_safe}:{policyName}", policy)
                };

                // Check per-user limit if enabled
                if (policy.PerUserLimit && !string.IsNullOrEmpty(userId))
                {
                    var userPolicyName = $"{policyName}:user";
                    if (_policies.TryGetValue(userPolicyName, out var userPolicy))
                    {
                        var userKey = $"{tenantId_safe}:{userId}";
                        checks.Add((userKey, $"{userKey}:{userPolicyName}", userPolicy));
                    }
                    else
                    {
                        _logger.LogWarning("Unknown rate limit policy: {PolicyName}", userPolicyName);
                    }
                }

                foreach (var (identifier, windowKey, checkPolicy) in checks)
                {
                    var count = CountActive(windowKey, checkPolicy, now);
                    if (count >= checkPolicy.MaxRequests)
                    {
                        _logger.LogWarning(
                            "Rate limit exceeded for {Identifier} on policy {PolicyName} ({Count}/{Max})",
                            identifier,
                            checkPolicy.PolicyName,
                            count,
                            checkPolicy.MaxRequests);

                        return false;
                    }
                }

                foreach (var (_, windowKey, checkPolicy) in checks)
                {
                    Record(windowKey, checkPolicy, now);
                }

                return true;
            }
        }

        /// <summary>
        /// Drops expired timestamps from the window and returns the number still active.
        /// Caller must hold _lockObject. Does not create a window.
        /// </summary>
        private int CountActive(string windowKey, RateLimitPolicy policy, DateTime now)
        {
            if (!_windows.TryGetValue(windowKey, out var window))
                return 0;

            TrimExpired(window, policy.WindowSeconds, now);
            return window.Timestamps.Count;
        }

        /// <summary>
        /// Appends a timestamp to the window, creating it if needed. Caller must hold _lockObject.
        /// </summary>
        private void Record(string windowKey, RateLimitPolicy policy, DateTime now)
        {
            if (!_windows.TryGetValue(windowKey, out var window))
            {
                window = new RequestWindow { WindowStart = now, PolicyName = policy.PolicyName };
                _windows[windowKey] = window;
            }

            window.Timestamps.Enqueue(now);
        }

        private static void TrimExpired(RequestWindow window, int windowSeconds, DateTime now)
        {
            while (window.Timestamps.Count > 0 &&
                   (now - window.Timestamps.Peek()).TotalSeconds > windowSeconds)
            {
                window.Timestamps.Dequeue();
            }
        }

        /// <summary>
        /// Every SweepInterval calls, removes windows whose timestamps have all expired, and windows
        /// whose policy is no longer registered. Caller must hold _lockObject.
        /// </summary>
        private void SweepIfDue(DateTime now)
        {
            if (++_callsSinceSweep < SweepInterval)
                return;

            _callsSinceSweep = 0;

            var stale = new List<string>();
            foreach (var (key, window) in _windows)
            {
                if (!_policies.TryGetValue(window.PolicyName, out var policy))
                {
                    stale.Add(key);
                    continue;
                }

                TrimExpired(window, policy.WindowSeconds, now);
                if (window.Timestamps.Count == 0)
                    stale.Add(key);
            }

            foreach (var key in stale)
            {
                _windows.Remove(key);
            }
        }

        /// <summary>
        /// Gets the current rate limit status for an identifier.
        /// Includes remaining requests and reset time.
        /// </summary>
        public RateLimitStatus GetStatus(string identifier, string policyName = "default")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
            lock (_lockObject) // atomic update
            {
                if (!_policies.TryGetValue(policyName, out var policy))
                {
                    return new RateLimitStatus { IsAllowed = true };
                }

                var windowKey = $"{identifier}:{policyName}";
                var now = DateTime.UtcNow;

                RequestWindow window;
                if (!_windows.TryGetValue(windowKey, out window!))
                {
                    window = new RequestWindow { WindowStart = now };
                }

                // Clean up expired timestamps
                while (window.Timestamps.Count > 0 &&
                       (now - window.Timestamps.Peek()).TotalSeconds > policy.WindowSeconds)
                {
                    window.Timestamps.Dequeue();
                }

                var resetTime = window.Timestamps.Count > 0
                    ? window.Timestamps.Peek().AddSeconds(policy.WindowSeconds)
                    : now;

                return new RateLimitStatus
                {
                    IsAllowed = window.Timestamps.Count < policy.MaxRequests,
                    RequestsMade = window.Timestamps.Count,
                    MaxRequests = policy.MaxRequests,
                    ResetTime = resetTime
                };
            }
        }

        /// <summary>
        /// Resets the rate limit counter for a specific identifier.
        /// Used for administrative purposes (e.g., quota resets).
        /// </summary>
        public void Reset(string identifier, string policyName = "default")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
            lock (_lockObject) // atomic update
            {
                var windowKey = $"{identifier}:{policyName}";
                _windows.Remove(windowKey);
                _logger.LogInformation("Rate limit reset for {Identifier} on policy {PolicyName}", identifier, policyName);
            }
        }

        /// <summary>
        /// Clears all rate limiting windows.
        /// Useful for testing or system maintenance.
        /// </summary>
        public void ResetAll()
        {
            lock (_lockObject) // atomic update
            {
                var count = _windows.Count;
                _windows.Clear();
                _logger.LogInformation("Cleared all rate limiting windows ({Count} entries)", count);
            }
        }

        /// <summary>
        /// Returns a string representation of the sliding window rate limiter, including its policies and tracked client count.
        /// </summary>
        /// <returns>A string describing the policies and number of tracked clients.</returns>
        public override string ToString()
        {
            lock (_lockObject) // atomic update
            {
                var policiesString = string.Join(", ", _policies.Values.Select(p => p.ToString()));
                return $"SlidingWindowRateLimiter {{ Policies = [{policiesString}], TrackedClients = {_windows.Count} }}";
            }
        }
    }
}
