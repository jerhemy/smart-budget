using SmartBudget.Application.Categories;
using SmartBudget.Application.Dashboard;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Tests;

public class CategoryTests
{
    // Invented descriptions and amounts in common bank-statement formats. Never paste real statement data here.
    [Theory]
    [InlineData("KROGER #1234", -50, "FOOD_GROCERIES")]
    [InlineData("WM SUPERCENTER Wal-Mart", -50, "FOOD_GROCERIES")]
    [InlineData("MCDONALD'S F12345", -50, "FOOD_FAST")]
    [InlineData("T-MOBILE PAYMENTS", -50, "UTIL_PHONE")]
    [InlineData("XCEL ENERGY BILLPAY", -50, "UTIL_POWER")]
    [InlineData("CARDMEMBER SERV EPAYMENT ACH PMT", -50, "DEBT_CREDIT_CARD")]
    [InlineData("EXAMPLE BANK CREDIT CRD AUTOPAY", -50, "DEBT_CREDIT_CARD")]
    [InlineData("TARGET AUTO PYMT", -50, "DEBT_CREDIT_CARD")]
    [InlineData("LOWES ONLINE PMT", -50, "DEBT_CREDIT_CARD")]
    [InlineData("Klarna WEB PAY", -50, "DEBT_LOAN")]
    [InlineData("EXAMPLE MOTORS Auto Loan", -50, "AUTO_LOAN")]
    [InlineData("STATE DMV WEB STATE DMV WEB", -50, "AUTO_REG")]
    [InlineData("EXAMPLE INSURANCE debitpmt", -50, "HOUSING_INSURANCE")]
    [InlineData("Interest Earned", 50, "INC_INTEREST")]
    [InlineData("EXAMPLE BANK SAVINGS TRANSFER", -50, "SAVE_SAVINGS")]
    [InlineData("TO DOE JANE ON 01/01 REF ZELLE", -50, "LIFE_P2P")]
    [InlineData("ONLINE TRANSFER FROM EXAMPLE", 50, "XFER_INTERNAL")]
    [InlineData("BUDGET RENT-A-CAR", -50, "LIFE_TRAVEL")]
    [InlineData("EXAMPLE US CREDITCARD", -50, "DEBT_CREDIT_CARD")]
    [InlineData("Sunrun WEB PYMNT", -50, "DEBT_LOAN")]
    [InlineData("SUNNOVA FINANC ECHECKPAY", -50, "DEBT_LOAN")]
    [InlineData("EXAMPLE COUNTY TAXPAYMENT", -50, "HOUSING_TAX")]
    [InlineData("EXAMPLE Student AR EXU PAYMNT", -50, "LIFE_EDUCATION")]
    [InlineData("AZ LOT KROGER 1234", -50, "LIFE_ENTERTAINMENT")]
    [InlineData("EXAMPLE BURRITO BARN", -50, "FOOD_RESTAURANTS")]
    [InlineData("SQ *FIVE GUYS", -50, "FOOD_FAST")]
    [InlineData("MACYS.COM", -50, "LIFE_SHOPPING")]
    [InlineData("EXAMPLE HDWE", -50, "HOUSING_IMPROVE")]
    [InlineData("Initial Balance", 50, "XFER_INITIAL")]
    [InlineData("opening balance", -50, "XFER_INITIAL")]
    [InlineData(" Starting  Balance: ", 50, "XFER_INITIAL")]
    [InlineData("Beginning Balance", 50, "XFER_INITIAL")]
    [InlineData("INTEREST ON OPENING BALANCE", 50, "INC_INTEREST")]
    [InlineData("OPENING BALANCE BONUS", 50, null)]
    [InlineData("EXAMPLE CORNER SHOP", -50, null)]
    [InlineData("EXAMPLE WIDGETS DEPOSIT", 50, null)]   // recognised via recurring detection instead
    [InlineData("TO EXAMPLE HOLDINGS LLC", -50, null)]
    public void Built_in_rules_categorize_common_descriptions(string description, double amount, string? expected)
    {
        Assert.Equal(expected, BuiltInCategoryRules.Match(description, (long)Math.Round(amount * 100)));
    }

    private static readonly Category Groceries = new(1, "FOOD_GROCERIES", "Groceries", 10, "Food", CategoryKind.Expense, 1, 30);
    private static readonly Category Shopping = new(2, "LIFE_SHOPPING", "Shopping", 20, "Lifestyle", CategoryKind.Expense, 1, 80);
    private static readonly Category Paycheck = new(3, "INC_PAYCHECK", "Paycheck", 30, "Income", CategoryKind.Income, 1, 5);
    private static readonly Category Savings = new(4, "SAVE_SAVINGS", "Savings", 40, "Savings", CategoryKind.Transfer, 1, 70);
    private static readonly Category[] All = [Groceries, Shopping, Paycheck, Savings];

    [Fact]
    public void Resolver_priority_is_manual_then_merchant_rule_then_built_in_then_paycheck()
    {
        var rules = new Dictionary<string, long> { [LedgerAnalytics.MerchantKey("SAFEWAY #1234")] = Shopping.Id };
        var resolver = new CategoryResolver(All, rules, recurringIncomeTransactionIds: new HashSet<long> { 99 });

        Assert.Equal((Groceries, CategorySource.Manual), Pair(resolver.Resolve(1, "SAFEWAY #1234", -500, Groceries.Id)));
        Assert.Equal((Shopping, CategorySource.MerchantRule), Pair(resolver.Resolve(1, "SAFEWAY #0999", -500, null)));
        Assert.Equal((Groceries, CategorySource.Automatic), Pair(resolver.Resolve(1, "KROGER 123", -500, null)));
        Assert.Equal((Paycheck, CategorySource.RecurringDeposit), Pair(resolver.Resolve(99, "ACME CORP", 250000, null)));
        Assert.Equal(CategorySource.None, resolver.Resolve(98, "ACME CORP", 250000, null).Source);

        static (Category?, CategorySource) Pair(ResolvedCategory r) => (r.Category, r.Source);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Initial_balance_is_not_income_or_spending_and_never_hides_a_matching_transaction(int sign)
    {
        var initial = new Category(5, Category.InitialBalanceCode, "Initial Balance", 50, "Transfers", CategoryKind.Transfer, 2, 90);
        var day = new DateOnly(2025, 6, 1);

        // Same amount, opposite sign, other account: would look like a transfer.
        var txns = LedgerAnalytics.MarkTransfers(
        [
            new LedgerTxn(1, 1, "Checking", day, "Initial Balance", sign * 50000, "Manual") { Category = initial },
            new LedgerTxn(2, 2, "Savings", day, "Something real", -sign * 50000, "Qfx"),
        ]);

        Assert.All(txns, t => Assert.False(t.IsTransfer));
        var june = LedgerAnalytics.Summarize(txns, day, day);
        Assert.Equal((sign < 0 ? 50000L : 0L, sign > 0 ? 50000L : 0L), (june.IncomeCents, june.SpendingCents));
    }

    [Fact]
    public void Income_is_never_paired_as_a_transfer_with_a_same_sized_charge_in_another_account()
    {
        var cardPayment = new Category(6, "DEBT_CREDIT_CARD", "Credit Card Payments", 60, "Debt Payments", CategoryKind.Expense, 3, 60);

        // A bill paid from one account three days before a paycheck of the same amount lands in another.
        var txns = LedgerAnalytics.MarkTransfers(
        [
            new LedgerTxn(1, 1, "Checking A", new(2025, 6, 10), "EXAMPLE BANK AUTOPAY PAYMENT", -200000, "Qfx") { Category = cardPayment },
            new LedgerTxn(2, 2, "Checking B", new(2025, 6, 13), "EXAMPLE CORP PAYROLL", 200000, "Qfx")
                { Category = Paycheck, CategorySource = CategorySource.Automatic },
            new LedgerTxn(3, 1, "Checking A", new(2025, 6, 20), "TO EXAMPLE SAVINGS", -50000, "Qfx") { Category = Savings },
            // A monthly transfer only guessed to be pay because it recurs: still paired.
            new LedgerTxn(4, 3, "Savings", new(2025, 6, 20), "FROM EXAMPLE CHECKING", 50000, "Qfx")
                { Category = Paycheck, CategorySource = CategorySource.RecurringDeposit },
        ]);

        Assert.Equal([false, false, true, true], txns.Select(t => t.IsTransfer));
        var june = LedgerAnalytics.Summarize(txns, new(2025, 6, 1), new(2025, 6, 30));
        Assert.Equal((200000L, 200000L), (june.IncomeCents, june.SpendingCents));
    }

    [Fact]
    public void Refunds_reduce_their_category_and_transfer_kinds_are_excluded()
    {
        static LedgerTxn T(long id, decimal amount, Category? c) =>
            new(id, 1, "Checking", new DateOnly(2025, 6, (int)id), "X", (long)(amount * 100), "Qfx") { Category = c };

        var txns = new[]
        {
            T(1, -100m, Shopping),
            T(2, 30m, Shopping),     // refund
            T(3, 2000m, Paycheck),
            T(4, -500m, Savings),    // moved to savings: not spending
            T(5, -20m, null),        // uncategorised charge still counts
            T(6, 15m, null),         // uncategorised deposit still counts
        };

        var june = LedgerAnalytics.Summarize(txns, new(2025, 6, 1), new(2025, 6, 30));
        Assert.Equal(201500L, june.IncomeCents);
        Assert.Equal(9000L, june.SpendingCents);

        var byCategory = LedgerAnalytics.SpendingByCategory(txns, new(2025, 6, 1), new(2025, 6, 30), new(2025, 5, 1), new(2025, 5, 31));
        Assert.Equal([("Shopping", 7000L), ("Uncategorized", 2000L)], byCategory.Select(c => (c.Name, c.SpendingCents)));
    }
}
