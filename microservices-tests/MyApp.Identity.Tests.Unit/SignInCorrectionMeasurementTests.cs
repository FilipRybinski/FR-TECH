using System.Diagnostics;
using System.Text.Json;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shared.Core.Exceptions;

namespace MyApp.Identity.Tests.Unit;

/// <summary>A fact that runs only when the named environment variable is set (the measurements that need a Release build or other processes).</summary>
public sealed class OptInFactAttribute : FactAttribute
{
    public OptInFactAttribute(string variable)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)))
        {
            Skip = $"opt-in: set {variable}=1 to run";
        }
    }
}

/// <summary>Adds a fixed delay to every password verification (the positive control of the timing measurement).</summary>
internal sealed class DelayedPasswordManager(IPasswordManager inner, TimeSpan delay) : IPasswordManager
{
    public string Secure(string password) => inner.Secure(password);

    public PasswordVerification Verify(string password, string? securedPassword)
    {
        Thread.Sleep(delay);
        return inner.Verify(password, securedPassword);
    }
}

/// <summary>
/// Measurements of the sign-in correction that need more than one process or a Release build (KON-01 4d plan, C2 and D11). Opt-in:
/// <c>MYAPP_TEST_C2=1</c> starts two worker processes against one PostgreSQL; <c>MYAPP_TEST_TIMING=1</c> runs the timing comparison.
/// The result lines hold counts and times only: no address, code, hash or parameter value.
/// </summary>
public sealed class SignInCorrectionMeasurementTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string WorkerVariable = "MYAPP_C2_WORKER";

    private async Task<Guid> RoleIdAsync()
    {
        await using var db = database.NewContext();
        return (await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User")).Id;
    }

    private async Task SeedAsync(string email, string hash)
    {
        await using var db = database.NewContext();
        var account = new _Identity(email, hash, await RoleIdAsync(), "1", DateTime.UtcNow);
        account.ConfirmEmail(DateTime.UtcNow);
        db.Identities.Add(account);
        await db.SaveChangesAsync();
    }

    // ---- C2: two real processes ----

    private sealed record WorkerResult(string Label, int Pid, string Kind, int Verified, int Plain, int Locked);

    [OptInFact("MYAPP_TEST_C2")]
    public async Task C2_two_processes_use_exactly_the_allowed_checks()
    {
        var folder = Path.GetDirectoryName(typeof(SignInCorrectionMeasurementTests).Assembly.Location)!;
        var configuration = new DirectoryInfo(folder).Parent!.Name;
        var project = Path.GetFullPath(Path.Combine(folder, "..", "..", "..", "MyApp.Identity.Tests.Unit.csproj"));
        var lines = new List<string>();
        foreach (var kind in new[] { "password", "code" })
        {
            var email = $"c2-{Guid.NewGuid():N}@example.com";
            await SeedAsync(email, "hashed:password");
            if (kind == "code")
            {
                await using var issuing = new SignInSet(database.ConnectionString, signUpEnabled: false);
                Assert.NotNull(await issuing.MailedCodeAsync(email));
            }

            int before = await ReservationsAsync();
            var start = DateTime.UtcNow.AddSeconds(15).Ticks;
            var output = Path.Combine(Path.GetTempPath(), $"c2-{Guid.NewGuid():N}");
            Directory.CreateDirectory(output);
            var processes = new[] { "A", "B" }.Select(label => Process.Start(new ProcessStartInfo("dotnet",
                $"test \"{project}\" -c {configuration} --no-build -nologo --filter \"FullyQualifiedName~C2_worker\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                Environment =
                {
                    [WorkerVariable] = label, ["MYAPP_C2_CONN"] = database.ConnectionString, ["MYAPP_C2_EMAIL"] = email,
                    ["MYAPP_C2_KIND"] = kind, ["MYAPP_C2_START"] = start.ToString(), ["MYAPP_C2_OUT"] = output,
                },
            })!).ToArray();
            foreach (var process in processes)
            {
                var text = process.StandardOutput.ReadToEndAsync();
                _ = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
                var log = await text;
                Assert.True(process.ExitCode == 0, "worker failed: " + log[^Math.Min(1500, log.Length)..]);
            }

            var results = Directory.GetFiles(output).Select(f => JsonSerializer.Deserialize<WorkerResult>(File.ReadAllText(f))!).ToArray();
            Assert.Equal(2, results.Length);
            Assert.Equal(2, results.Select(r => r.Pid).Distinct().Count());
            var verified = results.Sum(r => r.Verified);
            var granted = await ReservationsAsync() - before;
            lines.Add($"C2 {kind}: processes=2 pids={string.Join(",", results.Select(r => $"{r.Label}:{r.Pid}"))} "
                + $"verified={string.Join("+", results.Select(r => r.Verified))}={verified} reservations={granted} "
                + $"plain-refusals={results.Sum(r => r.Plain)} lockout-answers={results.Sum(r => r.Locked)}");
            Assert.Equal(5, verified);
            Assert.Equal(5, granted);
            Assert.Equal(4, results.Sum(r => r.Plain));
            Assert.Equal(46, results.Sum(r => r.Locked));
            Directory.Delete(output, recursive: true);
        }

        WriteResult("MYAPP_TEST_C2", lines);
    }

    private async Task<int> ReservationsAsync()
    {
        await using var db = database.NewContext();
        return (await db.SignInAttempts.AsNoTracking().ToListAsync()).Sum(r => r.Reservations.Length);
    }

    [OptInFact(WorkerVariable)]
    public async Task C2_worker()
    {
        var conn = Environment.GetEnvironmentVariable("MYAPP_C2_CONN")!;
        var email = Environment.GetEnvironmentVariable("MYAPP_C2_EMAIL")!;
        var kind = Environment.GetEnvironmentVariable("MYAPP_C2_KIND")!;
        var start = new DateTime(long.Parse(Environment.GetEnvironmentVariable("MYAPP_C2_START")!), DateTimeKind.Utc);
        var verified = 0;
        var wrong = new string('9', EmailSignInCodes.Length);
        var tasks = Enumerable.Range(0, 25).Select(_ => Task.Run(async () =>
        {
            var recorder = new SqlRecorder();
            var passwords = new FakePasswordManager { OnVerify = () => Interlocked.Increment(ref verified) };
            await using var set = new SignInSet(conn, false, passwords, null, recorder);
            while (DateTime.UtcNow < start) await Task.Yield();
            try
            {
                if (kind == "password") await set.Password.HandleAsync(new SignIn(email, FakePasswordManager.WrongPassword), default);
                else await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, wrong), default);
                return (Answer: "signed-in", Counted: recorder.Verifications);
            }
            catch (TooManySignInAttemptsException)
            {
                return (Answer: "locked", Counted: recorder.Verifications);
            }
            catch (CustomException)
            {
                return (Answer: "plain", Counted: recorder.Verifications);
            }
        })).ToArray();
        var answers = await Task.WhenAll(tasks);

        var result = new WorkerResult(Environment.GetEnvironmentVariable(WorkerVariable)!, Environment.ProcessId, kind,
            kind == "password" ? verified : answers.Sum(a => a.Counted), answers.Count(a => a.Answer == "plain"),
            answers.Count(a => a.Answer == "locked"));
        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPP_C2_OUT")!, $"{result.Label}.json"),
            JsonSerializer.Serialize(result));
    }

    // ---- D11: the time of a wrong password by account state ----

    private static double Percentile(List<double> sorted, double p) => sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(p * sorted.Count) - 1)];

    private static (double Median, double P95) Summary(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return (Percentile(sorted, 0.5), Percentile(sorted, 0.95));
    }

    private static (double Median, double P95, double MedianLow, double MedianHigh, double P95Low, double P95High) Difference(
        List<double> group, List<double> baseline, Random random)
    {
        var a = Summary(group);
        var b = Summary(baseline);
        var medians = new List<double>();
        var p95s = new List<double>();
        for (var i = 0; i < 1000; i++)
        {
            var x = Summary(Enumerable.Range(0, group.Count).Select(_ => group[random.Next(group.Count)]));
            var y = Summary(Enumerable.Range(0, baseline.Count).Select(_ => baseline[random.Next(baseline.Count)]));
            medians.Add(x.Median - y.Median);
            p95s.Add(x.P95 - y.P95);
        }

        medians.Sort();
        p95s.Sort();
        return (a.Median - b.Median, a.P95 - b.P95, medians[25], medians[974], p95s[25], p95s[974]);
    }

    /// <summary>"Outside" = the whole interval lies beyond a threshold; "inside" = it lies within ±threshold.</summary>
    private static string Verdict((double Median, double P95, double MedianLow, double MedianHigh, double P95Low, double P95High) d)
    {
        const double medianLimit = 5, p95Limit = 15;
        if (d.MedianLow > medianLimit || d.MedianHigh < -medianLimit || d.P95Low > p95Limit || d.P95High < -p95Limit) return "outside";
        if (d.MedianLow >= -medianLimit && d.MedianHigh <= medianLimit && d.P95Low >= -p95Limit && d.P95High <= p95Limit) return "inside";
        return "inconclusive";
    }

    [OptInFact("MYAPP_TEST_TIMING")]
    public async Task D11_a_wrong_password_takes_the_same_time_for_every_account_state()
    {
#if DEBUG
        Assert.Fail("The timing measurement needs a Release build.");
#endif
        var seed = Random.Shared.Next();
        var current = new PasswordManager(new PasswordHasher<_Identity>());
        var oldHasher = new PasswordHasher<_Identity>(Microsoft.Extensions.Options.Options.Create(
            new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 }));
        var currentHash = current.Secure("synthetic-password");
        var oldHash = oldHasher.HashPassword(null!, "synthetic-password");
        var lines = new List<string> { $"D11 seed={seed} samples=300 per group per run; thresholds median ±5 ms, p95 ±15 ms; Release" };
        var failed = false;

        foreach (var load in new[] { false, false, false, true, true, true })
        {
            var random = new Random(seed++);
            using var stop = new CancellationTokenSource();
            var busy = load
                ? Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount / 2)).Select(_ => Task.Run(() =>
                {
                    var x = 1.0;
                    while (!stop.IsCancellationRequested) x = Math.Sqrt(x + 1);
                })).ToArray()
                : [];

            var plan = new List<(string Group, string Email)>();
            foreach (var group in new[] { "absent", "absent2", "current", "old", "delayed" })
            {
                for (var i = 0; i < 300; i++)
                {
                    var email = $"d11-{Guid.NewGuid():N}@example.com";
                    if (group == "current") await SeedAsync(email, currentHash);
                    if (group == "old") await SeedAsync(email, oldHash);
                    plan.Add((group, email));
                }
            }

            var times = new Dictionary<string, List<double>>();
            foreach (var (group, email) in plan.OrderBy(_ => random.Next()))
            {
                IPasswordManager passwords = group == "delayed" ? new DelayedPasswordManager(current, TimeSpan.FromMilliseconds(20)) : current;
                await using var set = new SignInSet(database.ConnectionString, signUpEnabled: false, passwords);
                var timer = Stopwatch.StartNew();
                try
                {
                    await set.Password.HandleAsync(new SignIn(email, "wrong-password"), default);
                }
                catch (CustomException)
                {
                }

                timer.Stop();
                if (!times.TryGetValue(group, out var list)) times[group] = list = [];
                list.Add(timer.Elapsed.TotalMilliseconds);
            }

            stop.Cancel();
            await Task.WhenAll(busy);

            var verdicts = new Dictionary<string, string>();
            lines.Add($"run load={(load ? "background" : "idle")}:");
            foreach (var group in new[] { "absent2", "current", "old", "delayed" })
            {
                var d = Difference(times[group], times["absent"], random);
                verdicts[group] = Verdict(d);
                lines.Add($"  {group} vs absent: median {d.Median:F1} ms [{d.MedianLow:F1}; {d.MedianHigh:F1}], p95 {d.P95:F1} ms "
                    + $"[{d.P95Low:F1}; {d.P95High:F1}] => {verdicts[group]}");
            }

            failed |= verdicts["absent2"] != "inside" || verdicts["delayed"] != "outside" || verdicts["current"] != "inside"
                      || verdicts["old"] != "inside";
        }

        lines.Add(failed ? "D11 result: NOT PASSED (see the groups above)" : "D11 result: PASSED");
        WriteResult("MYAPP_TEST_TIMING", lines);
        Assert.False(failed, string.Join(Environment.NewLine, lines));
    }

    private static void WriteResult(string variable, List<string> lines)
    {
        var path = Environment.GetEnvironmentVariable(variable + "_OUT");
        if (!string.IsNullOrEmpty(path)) File.WriteAllLines(path, lines);
    }
}
