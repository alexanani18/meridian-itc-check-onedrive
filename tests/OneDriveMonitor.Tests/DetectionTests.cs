using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Tests;

public class ConfigProbeTests
{
    private sealed class FakeReader : IAccountsRegistryReader
    {
        public AccountsRegistryInfo? Info;
        public Exception? Throw;
        public AccountsRegistryInfo Read() => Throw is null ? Info! : throw Throw;
    }

    private static ConfigState Check(AccountsRegistryInfo? info, Exception? ex = null) =>
        new OneDriveConfigProbe(new FakeReader { Info = info, Throw = ex }).Check();

    [Fact]
    public void Account_with_user_folder_is_detected() =>
        Assert.Equal(ConfigState.Detected, Check(new(true, true, 2, 1)));

    [Theory]
    [InlineData(true, false, 0, 0)]  // fara cheia Accounts
    [InlineData(true, true, 0, 0)]   // Accounts goala
    public void No_account_entries_means_missing(bool root, bool accounts, int subkeys, int withFolder) =>
        Assert.Equal(ConfigState.Missing, Check(new(root, accounts, subkeys, withFolder)));

    [Fact]
    public void Account_entries_without_user_folder_are_inconclusive() =>
        Assert.Equal(ConfigState.Unknown, Check(new(true, true, 1, 0)));

    [Fact]
    public void Missing_root_key_is_inconclusive() =>
        Assert.Equal(ConfigState.Unknown, Check(new(false, false, 0, 0)));

    [Fact]
    public void Registry_errors_are_inconclusive_not_missing() =>
        Assert.Equal(ConfigState.Unknown, Check(null, new UnauthorizedAccessException()));
}

public class LocatorTests
{
    [Theory]
    [InlineData(@"C:\Program Files\Microsoft OneDrive\OneDrive.exe", true)]
    [InlineData(@"c:\x\onedrive.EXE", true)]
    [InlineData(@"\\server\share\OneDrive.exe", false)]
    [InlineData(@"OneDrive.exe", false)]
    [InlineData(@"C:\x\evil.exe", false)]
    [InlineData(@"C:\x\OneDrive.exe.bat", false)]
    public void Path_shape_is_validated(string path, bool expected) =>
        Assert.Equal(expected, OneDriveLocator.HasSafeShape(path));

    [Theory]
    [InlineData("\"C:\\a b\\OneDrive.exe\" /background", "C:\\a b\\OneDrive.exe")]
    [InlineData("C:\\a\\OneDrive.exe /background", "C:\\a\\OneDrive.exe")]
    [InlineData("", null)]
    [InlineData("nu-este-comanda", null)]
    public void Executable_is_extracted_from_a_command(string command, string? expected) =>
        Assert.Equal(expected, OneDriveLocator.ExtractExePath(command));

    [Fact]
    public void First_trusted_candidate_wins_and_missing_ones_are_not_reported()
    {
        var v = new FakeValidator();
        v.Results[@"C:\a\OneDrive.exe"] = ExecutableValidation.NotFound;
        v.Results[@"C:\b\OneDrive.exe"] = ExecutableValidation.Trusted;
        v.Results[@"C:\c\OneDrive.exe"] = ExecutableValidation.Trusted;

        var found = new OneDriveLocator(() => new[] { "", @"C:\a\OneDrive.exe", @"C:\b\OneDrive.exe", @"C:\c\OneDrive.exe" }, v).Find();

        Assert.Equal(@"C:\b\OneDrive.exe", found.TrustedPath);
        Assert.Empty(found.Rejected);
    }

    [Fact]
    public void Untrusted_candidates_are_never_selected_and_are_reported()
    {
        var v = new FakeValidator();
        v.Results[@"C:\a\OneDrive.exe"] = ExecutableValidation.Unsigned;
        v.Results[@"C:\b\OneDrive.exe"] = ExecutableValidation.UntrustedPublisher;
        v.Results[@"C:\c\OneDrive.exe"] = ExecutableValidation.Unverifiable;

        var found = new OneDriveLocator(() => new[] { @"C:\a\OneDrive.exe", @"C:\b\OneDrive.exe", @"C:\c\OneDrive.exe" }, v).Find();

        Assert.Null(found.TrustedPath);
        Assert.Equal(3, found.Rejected.Count);
    }

    [Fact]
    public void Trusted_candidate_after_a_rejected_one_is_still_selected()
    {
        var v = new FakeValidator();
        v.Results[@"C:\evil\OneDrive.exe"] = ExecutableValidation.InvalidSignature;
        v.Results[@"C:\good\OneDrive.exe"] = ExecutableValidation.Trusted;

        var found = new OneDriveLocator(() => new[] { @"C:\evil\OneDrive.exe", @"C:\good\OneDrive.exe" }, v).Find();

        Assert.Equal(@"C:\good\OneDrive.exe", found.TrustedPath);
        Assert.Single(found.Rejected);
    }

    [Fact]
    public void Duplicate_candidates_are_validated_once()
    {
        var v = new FakeValidator { Default = ExecutableValidation.Unsigned };
        new OneDriveLocator(() => new[] { @"C:\a\OneDrive.exe", @"c:\A\onedrive.exe" }, v).Find();
        Assert.Single(v.Asked);
    }

    [Fact]
    public void Launcher_refuses_any_executable_that_is_not_fully_trusted()
    {
        foreach (var result in Enum.GetValues<ExecutableValidation>().Where(r => r != ExecutableValidation.Trusted))
        {
            var launcher = new OneDriveLauncher(new FakeValidator { Default = result });
            Assert.False(launcher.TryStart(@"C:\Fake\OneDrive.exe", out var error));
            Assert.Contains(result.ToString(), error);
        }
    }

    [Fact]
    public void Launcher_with_the_real_validator_refuses_unsafe_paths_without_starting_anything()
    {
        var launcher = new OneDriveLauncher(new OneDriveExecutableValidator(new WinTrustAuthenticodeVerifier()));
        Assert.False(launcher.TryStart(@"\\server\share\OneDrive.exe", out var error));
        Assert.NotNull(error);
        Assert.False(launcher.TryStart(@"C:\Windows\System32\cmd.exe", out _)); // alt nume de fisier
        Assert.False(launcher.TryStart(@"OneDrive.exe", out _));                // cale relativa
    }
}
