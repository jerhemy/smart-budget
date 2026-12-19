using SmartBudget.Application;
using SmartBudget.Application.Abstractions;
using SmartBudget.Application.Services;
using SmartBudget.Domain.Transactions;
using SmartBudget.Infrastructure.Persistence.Sqlite;
using SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

namespace SmartBudget.Tests;

public sealed class WatchFolderProcessorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sb-watch-" + Guid.NewGuid().ToString("N"));
    private readonly FakeImporter _importer = new();
    private readonly WatchFolderProcessor _processor;

    public WatchFolderProcessorTests()
    {
        Directory.CreateDirectory(_dir);
        _processor = new WatchFolderProcessor(_importer, () => Now);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private string Drop(string name, string content = "ok")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static readonly DateTime Now = new(2026, 12, 19, 14, 15, 2);

    private string Processed(string name) => Path.Combine(_dir, WatchFolderProcessor.ProcessedFolderName, name);

    private Task<WatchFolderScan> Scan(WatchedFileAction action = WatchedFileAction.MoveToProcessed) =>
        _processor.ScanAsync(_dir, action, default);

    [Fact]
    public async Task An_imported_file_is_moved_to_the_processed_subfolder()
    {
        var path = Drop("jan.qfx");

        var scan = await Scan();

        var file = Assert.Single(scan.Imported);
        Assert.Equal(("jan.qfx", 3, 1), (file.FileName, file.Inserted, file.SkippedAsDuplicate));
        Assert.Empty(scan.Problems);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(Processed("jan 2026-12-19 141502.qfx"))); // stamped with when it was imported

        // Nothing left to do, and the Processed subfolder is not scanned.
        Assert.Empty((await Scan()).Imported);
        Assert.Single(_importer.Calls);
    }

    [Fact]
    public async Task An_imported_file_is_deleted_when_configured_to()
    {
        var path = Drop("jan.qfx");

        Assert.Single((await Scan(WatchedFileAction.Delete)).Imported);

        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.Combine(_dir, WatchFolderProcessor.ProcessedFolderName)));
    }

    [Fact]
    public async Task A_file_with_the_same_name_as_an_earlier_one_does_not_overwrite_it()
    {
        Drop("jan.qfx", "first");
        await Scan();
        Drop("jan.qfx", "second");
        await Scan();

        // Even within the same second.
        Assert.Equal("first", File.ReadAllText(Processed("jan 2026-12-19 141502.qfx")));
        Assert.Equal("second", File.ReadAllText(Processed("jan 2026-12-19 141502 (2).qfx")));
    }

    [Fact]
    public async Task A_file_that_cannot_be_imported_is_left_untouched_and_reported_once()
    {
        var bad = Drop("notes.qfx", "fail");
        Drop("jan.qfx");

        var scan = await Scan(WatchedFileAction.Delete);

        Assert.Equal("jan.qfx", Assert.Single(scan.Imported).FileName);
        var problem = Assert.Single(scan.Problems);
        Assert.Equal((bad, "boom"), (problem.FilePath, problem.Message));
        Assert.Equal("fail", File.ReadAllText(bad));

        // Still reported, but not tried again while it is unchanged.
        scan = await Scan(WatchedFileAction.Delete);
        Assert.Equal(problem, Assert.Single(scan.Problems));
        Assert.Equal(2, _importer.Calls.Count);
    }

    [Fact]
    public async Task A_reported_file_is_retried_when_it_changes_and_forgotten_when_removed()
    {
        var path = Drop("jan.qfx", "fail");
        Assert.Single((await Scan()).Problems);

        File.WriteAllText(path, "now fine");
        var scan = await Scan();
        Assert.Single(scan.Imported);
        Assert.Empty(scan.Problems);

        var other = Drop("feb.qfx", "fail");
        Assert.Single((await Scan()).Problems);
        File.Delete(other);
        Assert.Empty((await Scan()).Problems);
    }

    [Fact]
    public async Task Unfinished_downloads_and_locked_files_are_ignored_until_ready()
    {
        Drop("jan.qfx.crdownload");
        Drop("feb.part");
        var path = Drop("mar.qfx");

        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            var scan = await Scan();
            Assert.Empty(scan.Imported);
            Assert.Empty(scan.Problems);
        }

        Assert.Equal("mar.qfx", Assert.Single((await Scan()).Imported).FileName);
        Assert.True(File.Exists(Path.Combine(_dir, "jan.qfx.crdownload")));
        Assert.True(File.Exists(Path.Combine(_dir, "feb.part")));
    }

    [Fact]
    public async Task A_missing_folder_is_an_error()
    {
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => _processor.ScanAsync(Path.Combine(_dir, "nope"), WatchedFileAction.Delete, default));
    }

    [Fact]
    public async Task Real_statements_import_and_everything_else_stays_put()
    {
        var data = Path.Combine(_dir, "data");
        var watch = Path.Combine(_dir, "watch");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(watch);

        var settings = new AppSettings { DataDirectory = data };
        var factory = new SqliteConnectionFactory(settings);
        new SqliteDbInitializer(factory, settings).Initialize();
        var accounts = new AccountRepository(factory);
        var processor = new WatchFolderProcessor(
            new StatementImportService(accounts, new TransactionRepository(factory)));

        File.WriteAllText(Path.Combine(watch, "checking.qfx"), """
            OFXHEADER:100
            DATA:OFXSGML

            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS>
            <BANKACCTFROM><BANKID>111<ACCTID>123456789<ACCTTYPE>CHECKING</BANKACCTFROM>
            <BANKTRANLIST>
            <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20250131<TRNAMT>-4.50<FITID>F1<NAME>COFFEE</STMTTRN>
            <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20250201<TRNAMT>100.00<FITID>F2<NAME>PAYCHECK</STMTTRN>
            </BANKTRANLIST>
            </STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """);
        File.WriteAllText(Path.Combine(watch, "garbage.qfx"), "this is not a statement");
        File.WriteAllText(Path.Combine(watch, "empty.ofx"), "<OFX><SIGNONMSGSRSV1></SIGNONMSGSRSV1></OFX>");
        File.WriteAllText(Path.Combine(watch, "receipt.pdf"), "%PDF");

        var scan = await processor.ScanAsync(watch, WatchedFileAction.MoveToProcessed, default);

        var imported = Assert.Single(scan.Imported);
        Assert.Equal(("checking.qfx", 2), (imported.FileName, imported.Inserted));
        Assert.Single(await accounts.GetAllAsync(default));
        Assert.Single(Directory.GetFiles(Path.Combine(watch, WatchFolderProcessor.ProcessedFolderName), "checking *.qfx"));

        Assert.Equal(["empty.ofx", "garbage.qfx", "receipt.pdf"], scan.Problems.Select(p => p.FileName).Order());
        Assert.All(scan.Problems, p => Assert.True(File.Exists(p.FilePath)));
    }

    /// <summary>Fails for files whose content is "fail"; otherwise reports 3 new, 1 duplicate.</summary>
    private sealed class FakeImporter : IStatementImportService
    {
        public List<string> Calls { get; } = [];

        public Task<InsertImportedResult> ImportStatementAsync(string filePath)
        {
            Calls.Add(filePath);
            if (File.ReadAllText(filePath) == "fail")
                throw new FormatException("boom");
            return Task.FromResult(new InsertImportedResult(3, 1));
        }
    }
}
