using Identity.Application.Queries.SignUp;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>The shared daily mail pool writes one warning at 80 % and one at 100 % (KON-R06); it never changes the answer to a person.</summary>
public class MailPoolWarningTests
{
    private readonly WarningLog<SignUpHandler> _log = new();
    private readonly FakeCounters _counters = new();
    private CountingPublisher _publisher = new();
    private readonly FakeUnitOfWork _unit = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));

    private SignUpHandler Handler(int globalPerDay = 300) => new(_counters, _publisher, _unit, new FakeRequestClient(),
        new FakeRequestLanguage(UserLanguage.Pl), _time, Options.Create(new SignInCodeConfiguration { SignUpLinkEnabled = true }),
        Options.Create(new SignUpLimitsConfiguration { GlobalPerDay = globalPerDay, PerIpPerDay = 1_000_000 }), _log);

    private Task SignUpAsync(SignUpHandler handler, string email = "pool@example.com") => handler.HandleAsync(new SignUp(email), default);

    [Fact]
    public async Task One_warning_at_80_percent_and_one_at_100_percent_per_day()
    {
        var handler = Handler();
        for (var i = 0; i < 305; i++)
        {
            await SignUpAsync(handler);
        }

        Assert.Equal(2, _log.Entries.Count);
        Assert.Contains("80%", _log.Entries[0]);
        Assert.Contains("240 of 300", _log.Entries[0]);
        Assert.Contains("100%", _log.Entries[1]);
        Assert.Contains("300 of 300", _log.Entries[1]);
    }

    [Fact]
    public async Task A_new_day_warns_again()
    {
        var handler = Handler(10);
        for (var i = 0; i < 12; i++)
        {
            await SignUpAsync(handler);
        }

        _time.Advance(TimeSpan.FromDays(1));
        for (var i = 0; i < 12; i++)
        {
            await SignUpAsync(handler);
        }

        Assert.Equal(4, _log.Entries.Count);
    }

    [Fact]
    public async Task Parallel_requests_write_exactly_one_entry_per_threshold()
    {
        var handler = Handler();
        await Task.WhenAll(Enumerable.Range(0, 400).Select(_ => Task.Run(() => SignUpAsync(handler))));

        Assert.Equal(1, _log.Entries.Count(e => e.Contains("80%")));
        Assert.Equal(1, _log.Entries.Count(e => e.Contains("100%")));
        Assert.Equal(2, _log.Entries.Count);
    }

    [Fact]
    public async Task The_answer_to_the_person_is_the_same_below_and_above_the_limit_and_the_entry_has_no_address()
    {
        var handler = Handler(2);
        await SignUpAsync(handler, "first.person@example.com");
        await SignUpAsync(handler, "second.person@example.com");
        var mailsBefore = _publisher.Count;

        await SignUpAsync(handler, "third.person@example.com");

        Assert.Equal(mailsBefore, _publisher.Count);
        Assert.DoesNotContain(_log.Entries, e => e.Contains("person") || e.Contains('@'));
    }

    [Fact]
    public async Task A_rolled_back_transaction_writes_no_warning()
    {
        _publisher = new CountingPublisher { Fails = true };
        var handler = Handler(1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => SignUpAsync(handler));

        Assert.Empty(_log.Entries);
        Assert.Equal(1, _unit.Rollbacks);
    }

    [Theory]
    [InlineData(300, 240)]
    [InlineData(10, 8)]
    [InlineData(1, 1)]
    public void The_warning_count_is_80_percent_rounded_up(int limit, int expected) =>
        Assert.Equal(expected, MailPoolWarning.WarningCount(limit));

    [Fact]
    public void A_pool_of_one_writes_only_the_entry_for_100_percent()
    {
        var log = new WarningLog<SignUpHandler>();

        MailPoolWarning.Report(log, 1, 1);

        Assert.Single(log.Entries);
        Assert.Contains("100%", log.Entries[0]);
    }

    private sealed class CountingPublisher : IMessagePublisher
    {
        private int _count;

        public bool Fails { get; init; }

        public int Count => Volatile.Read(ref _count);

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class
        {
            if (Fails)
            {
                throw new InvalidOperationException("publish failed");
            }

            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }

        public Task PublishAsync<T>(T message, Guid messageId, CancellationToken cancellationToken) where T : class =>
            PublishAsync(message, cancellationToken);
    }

    private sealed class FakeCounters : ISignUpCounterRepository
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, (DateTime Day, int Count)> _counts = [];

        public Task<int> ReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var (day, count) = _counts.GetValueOrDefault(key);
                if (day != now.Date)
                {
                    count = 0;
                }

                if (limit <= 0 || count >= limit)
                {
                    _counts[key] = (now.Date, count);
                    return Task.FromResult(0);
                }

                _counts[key] = (now.Date, count + 1);
                return Task.FromResult(count + 1);
            }
        }

        public async Task<bool> TryReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken) =>
            await ReserveAsync(key, limit, now, cancellationToken) > 0;

        public Task<bool> TryReserveCooldownAsync(string key, TimeSpan cooldown, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private sealed class WarningLog<T> : ILogger<T>
    {
        private readonly object _gate = new();
        private readonly List<string> _entries = [];

        public List<string> Entries
        {
            get
            {
                lock (_gate)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Warning)
            {
                return;
            }

            lock (_gate)
            {
                _entries.Add(formatter(state, exception));
            }
        }
    }
}
