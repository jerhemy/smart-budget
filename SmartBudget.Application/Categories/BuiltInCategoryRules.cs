using SmartBudget.Domain.Categories;

namespace SmartBudget.Application.Categories;

/// <summary>
/// Keyword rules that categorise common US merchants and bank descriptions with no setup. They are a
/// starting point: a merchant rule the user creates always wins. Rules are checked in order; the first match
/// returns a category code from <c>SqliteMigrations.SeedCategories</c>.
/// </summary>
public static class BuiltInCategoryRules
{
    private enum Sign { Any, Charge, Deposit }

    /// <param name="Phrases">Whole-word phrases; a trailing * makes the last word a prefix ("INTEREST*").</param>
    /// <param name="RequiresPayment">Only match when the description also says PAYMENT/PMT/AUTOPAY/….</param>
    private sealed record Rule(string Code, Sign Sign, string[] Phrases, bool RequiresPayment = false);

    private static readonly string[] PaymentWords =
        ["PAYMENT", "PAYMENTS", "PMT", "PYMT", "PYMNT", "PAYMNT", "EPAYMENT", "ECHECKPAY", "AUTOPAY", "AUTO PAY", "AUTOPYMT", "BILLPAY", "BILL PAY", "ONLINE PMT", "WEB PAY"];

    // The whole description must match: "INTEREST ON OPENING BALANCE" is not an initial balance.
    private static readonly HashSet<string> InitialBalanceDescriptions =
        [" INITIAL BALANCE ", " OPENING BALANCE ", " STARTING BALANCE ", " BEGINNING BALANCE "];

    private static readonly Rule[] Rules =
    [
        // ---- Deposits ----
        new("INC_INTEREST", Sign.Deposit, ["INTEREST*", "DIVIDEND*"]),
        new("INC_REFUND", Sign.Deposit, ["REFUND*", "RETURN", "REVERSAL", "CASHBACK", "CASH BACK", "REWARD*", "DISPUTE", "ADJUSTMENT", "DAILY CASH"]),
        new("INC_PAYCHECK", Sign.Deposit, ["PAYROLL", "DIR DEP", "DIRECT DEP*", "SALARY", "GLOBAL PAY", "PAYCHEX", "ADP", "GUSTO", "TRINET"]),

        // ---- Savings and transfers (any direction) ----
        new("SAVE_INVEST", Sign.Any, ["VANGUARD", "FIDELITY", "SCHWAB", "ROBINHOOD", "ETRADE", "E TRADE", "BETTERMENT", "WEALTHFRONT", "COINBASE", "ACORNS"]),
        new("SAVE_SAVINGS", Sign.Any, ["SAVINGS"]),
        new("LIFE_P2P", Sign.Charge, ["ZELLE", "VENMO", "CASH APP", "SQUARE CASH", "SQC"]),
        new("INC_OTHER", Sign.Deposit, ["ZELLE", "VENMO", "CASH APP", "SQUARE CASH"]),
        new("XFER_INTERNAL", Sign.Any, ["TRANSFER*", "XFER", "TRNSFR", "TRANSFR"]),

        // ---- Bills that also say PAYMENT, so they must come before the generic card/loan rules ----
        new("UTIL_PHONE", Sign.Charge, ["VERIZON", "T MOBILE", "TMOBILE", "AT T", "SPRINT", "CRICKET", "MINT MOBILE", "VISIBLE", "GOOGLE FI", "US CELLULAR"]),
        new("UTIL_INTERNET", Sign.Charge, ["COMCAST", "XFINITY", "COX COMM*", "COX CABLE", "SPECTRUM", "CENTURYLINK", "LUMEN", "DIRECTV", "DISH NETWORK", "FRONTIER", "GOOGLE FIBER", "STARLINK"]),
        new("UTIL_POWER", Sign.Charge, ["SRP", "SALT RIVER", "APS", "ARIZONA PUBLIC", "SOUTHWEST GAS", "ELECTRIC*", "PG E", "CON ED", "DUKE ENERGY", "XCEL", "ENERGY", "POWER CO", "NATURAL GAS"]),
        new("UTIL_WATER", Sign.Charge, ["WATER", "WASTE", "TRASH", "SANITATION", "REPUBLIC SERVICES", "SEWER"]),
        new("AUTO_INSURANCE", Sign.Charge, ["GEICO", "PROGRESSIVE", "ESURANCE", "DAIRYLAND"]),
        new("HOUSING_INSURANCE", Sign.Charge, ["AMICA", "STATE FARM", "ALLSTATE", "USAA", "FARMERS INS*", "LIBERTY MUTUAL", "NATIONWIDE", "TRAVELERS", "LEMONADE", "INSURANCE"]),
        new("HEALTH_INSURANCE", Sign.Charge, ["BCBS", "BLUE CROSS", "AETNA", "CIGNA", "UNITEDHEALTH*", "HUMANA", "KAISER"]),
        new("AUTO_LOAN", Sign.Charge, ["AUTO LOAN", "NISSAN", "TOYOTA FIN*", "HONDA FIN*", "FORD CREDIT", "GM FINANCIAL", "ALLY", "CARMAX AUTO", "TESLA FIN*", "HYUNDAI MOTOR", "KIA MOTORS FIN*"]),
        new("HOUSING_RENT", Sign.Charge, ["MORTGAGE", "RENT PAYMENT", "RENT PMT", "RENTCAFE", "RENTPAYMENT", "ROCKET MORTGAGE", "MR COOPER", "LOANCARE", "PROPERTY MGMT", "APARTMENT*"]),
        new("HOUSING_HOA", Sign.Charge, ["HOA", "HOMEOWNERS ASSOC*", "ASSOCIATION DUES"]),
        new("HOUSING_TAX", Sign.Charge, ["TAXPAYMENT", "TAX PAYMENT", "PROPERTY TAX", "COUNTY TAX*", "COUNTY TREAS*", "TREASURER", "IRS", "US TREASURY", "DEPT OF REVENUE", "DEPARTMENT OF REVENUE", "FRANCHISE TAX", "TAX PMT"]),
        new("LIFE_EDUCATION", Sign.Charge, ["TUITION", "STUDENT AR", "STUDENT ACCOUNT", "BURSAR"]),
        // Card issuers that are unambiguous even without a payment word ("EXAMPLE US CREDITCARD").
        new("DEBT_CREDIT_CARD", Sign.Charge, ["BARCLAYCARD", "CREDITCARD", "CREDIT CRD", "CRCARDPMT", "CARDMEMBER SERV*", "AMEX EPAYMENT", "APPLECARD GSBANK", "CITI CARD", "CHASE CREDIT"]),
        new("DEBT_LOAN", Sign.Charge, ["GOODLEAP", "SUNRUN", "SOLARCITY", "SUNNOVA", "MOSAIC SOLAR", "DIVIDEND FINANCE", "GREENSKY", "BREADPAY", "AFFIRM", "KLARNA", "AFTERPAY", "SOFI", "EARNEST", "NAVIENT", "NELNET", "MOHELA", "SERVICE FINANCE", "LENDINGCLUB", "UPSTART", "STUDENT LN", "STUDENT LOAN"]),

        // ---- Credit-card payments (including store cards) ----
        new("DEBT_CREDIT_CARD", Sign.Charge,
            ["CARD", "CRD", "AMEX", "AMERICAN EXPRESS", "CITI", "CHASE", "DISCOVER", "CAPITAL ONE", "CAPITALONE", "BARCLAY*",
             "SYNCHRONY", "SYNCB", "APPLECARD", "APPLE CARD", "GSBANK", "WF CREDIT", "BEST BUY", "HOME DEPOT", "TARGET", "MACYS",
             "KOHLS", "LOWES", "AMAZON CORP", "BANK OF AMERICA", "US BANK", "CREDIT ONE"],
            RequiresPayment: true),
        new("DEBT_LOAN", Sign.Charge, ["LOAN*", "FINANC*", "LENDING"], RequiresPayment: true),

        // ---- Everyday merchants ----
        // Lottery sold inside grocery stores ("AZ LOT KROGER 1234") must win over the store name.
        new("LIFE_ENTERTAINMENT", Sign.Charge, ["LOTTERY", "LOTTO", "AZ LOT", "POWERBALL"]),
        new("AUTO_FUEL", Sign.Charge, ["SHELL", "CHEVRON", "CIRCLE K", "QT", "QUIKTRIP", "EXXON*", "MOBIL", "ARCO", "VALERO", "PHILLIPS 66", "MAVERIK", "SPEEDWAY", "MURPHY USA", "SUNOCO", "BP", "COSTCO GAS", "SAMS FUEL", "LOVES", "PILOT", "FUEL"]),
        new("FOOD_COFFEE", Sign.Charge, ["STARBUCKS", "DUTCH BROS", "DUNKIN*", "PEETS", "COFFEE", "CARIBOU", "SCOOTERS"]),
        new("FOOD_DELIVERY", Sign.Charge, ["DOORDASH", "DD DOORDASH", "UBER EATS", "UBEREATS", "GRUBHUB", "POSTMATES", "INSTACART"]),
        new("FOOD_FAST", Sign.Charge, ["MCDONALD*", "TACO BELL", "WENDY*", "BURGER KING", "CHICK FIL A", "IN N OUT", "SONIC DRIVE*", "JACK IN THE BOX", "CHIPOTLE", "SUBWAY", "DOMINO*", "PIZZA HUT", "PANDA EXPRESS", "WHATABURGER", "DEL TACO", "POPEYES", "KFC", "ARBY*", "CULVER*", "DAIRY QUEEN", "FIVE GUYS", "LITTLE CAESARS", "PAPA JOHN*", "RAISING CANE*", "JERSEY MIKE*", "JIMMY JOHN*", "WINGSTOP", "CARLS JR", "HABIT", "SHAKE SHACK", "POTBELLY", "EINSTEIN BROS", "CAVA", "PANERA", "QDOBA", "WAFFLE HOUSE", "LJS", "LONG JOHN*", "ZAXBY*", "BOJANGLES", "STEAK N SHAKE", "FIREHOUSE SUB*", "MOD PIZZA", "BLAZE PIZZA", "PETER PIPER", "CHUCK E CHEESE"]),
        new("FOOD_GROCERIES", Sign.Charge, ["SAFEWAY", "KROGER", "FRYS", "FRY S", "WM SUPERC*", "WAL MART", "WALMART", "WALMART COM", "COSTCO*", "SPROUTS", "ALDI", "TRADER JOE*", "WHOLE FOODS", "WHOLEFDS", "BASHAS*", "ALBERTSONS", "SAMS CLUB", "SAMSCLUB", "HEB", "PUBLIX", "SMITHS", "FOOD CITY", "WINCO", "HARRIS TEETER", "MEIJER", "HY VEE", "GROCERY", "MARKET", "EL SUPER", "SHAMROCK FOOD*", "FOOD 4 LESS", "FOODS CO", "SUPERMERCADO", "CARNICERIA", "H MART", "99 RANCH"]),
        new("FOOD_RESTAURANTS", Sign.Charge, ["RESTAURANT*", "GRILL*", "CAFE", "BISTRO", "KITCHEN", "TAVERN", "BREWING", "BREWERY", "PIZZERIA", "SUSHI", "STEAKHOUSE", "CANTINA", "DINER", "TST", "OLIVE GARDEN", "APPLEBEE*", "CHILI S", "TEXAS ROADHOUSE", "RED ROBIN", "IHOP", "DENNY*", "CRACKER BARREL", "BUFFALO WILD", "OUTBACK", "CHEESECAKE", "PIZZA*", "BURRITO*", "TACOS", "TAQUERIA", "MEXICAN", "THAI", "PHO", "RAMEN", "NOODLE*", "WINGS", "CRAB", "SEAFOOD", "BBQ", "BAKERY", "DELI", "DONUT*", "BAGEL*", "CREAMERY", "ICE CREAM", "FROZEN YOGURT", "BOBA", "SMOOTHIE", "JUICE", "INDIA", "INDIAN", "CHINESE", "ASIAN", "TERIYAKI", "HIBACHI", "GYRO*", "SHAWARMA", "KABOB", "CREPE*", "EATERY", "BAR AND GRILL", "PUB", "WINERY"]),
        new("AUTO_REG", Sign.Charge, ["MVD", "DMV", "MOTOR VEHICLE*", "SERVICEARIZONA", "TAG RENEWAL"]),
        new("AUTO_SERVICE", Sign.Charge, ["AUTOZONE", "O REILLY*", "OREILLY", "NAPA", "JIFFY LUBE", "VALVOLINE", "DISCOUNT TIRE", "FIRESTONE", "PEP BOYS", "MIDAS", "MEINEKE", "CAR WASH", "AUTO REPAIR", "TIRE"]),
        new("AUTO_PARKING", Sign.Charge, ["PARKING", "PARKMOBILE", "TOLL*", "EZPASS", "E ZPASS", "SUNPASS", "FASTRAK"]),
        new("AUTO_RIDE", Sign.Charge, ["UBER", "LYFT", "VALLEY METRO", "TRANSIT", "AMTRAK"]),
        new("LIFE_SUBSCRIPTIONS", Sign.Charge, ["NETFLIX", "SPOTIFY", "HULU", "DISNEY PLUS", "DISNEYPLUS", "HBO*", "MAX COM", "APPLE COM BILL", "APPLE COM", "ITUNES", "YOUTUBE*", "PRIME VIDEO", "AMAZON PRIME", "PARAMOUNT", "PEACOCK", "AUDIBLE", "PATREON", "ADOBE", "MICROSOFT", "MSFT", "GOOGLE STORAGE", "GOOGLE ONE", "ICLOUD", "OPENAI", "CHATGPT", "DROPBOX", "SIRIUSXM", "NYTIMES", "WSJ", "CLAUDE AI", "ANTHROPIC"]),
        new("HEALTH_PHARMACY", Sign.Charge, ["CVS*", "WALGREENS", "RITE AID", "PHARMACY"]),
        new("HEALTH_MEDICAL", Sign.Charge, ["HOSPITAL", "MEDICAL", "CLINIC", "DENTAL", "DENTIST*", "ORTHODONT*", "PEDIATRIC*", "URGENT CARE", "LABCORP", "QUEST DIAG*", "OPTOMETR*", "VISION", "HEALTH", "DR ", "MD"]),
        new("HEALTH_FITNESS", Sign.Charge, ["PLANET FITNESS", "LA FITNESS", "LIFETIME FITNESS", "ORANGETHEORY", "PELOTON", "GYM", "YMCA", "CROSSFIT", "ANYTIME FITNESS", "EOS FITNESS"]),
        new("LIFE_ENTERTAINMENT", Sign.Charge, ["CINEMA*", "AMC", "HARKINS", "REGAL", "FANDANGO", "STEAM*", "PLAYSTATION", "XBOX", "NINTENDO", "TICKETMASTER", "STUBHUB", "BOWL*", "TOP GOLF", "TOPGOLF", "DAVE BUSTERS"]),
        new("LIFE_TRAVEL", Sign.Charge, ["AIRLINE*", "SOUTHWEST AIR*", "SOUTHWES", "AMERICAN AIR*", "DELTA AIR*", "UNITED AIR*", "ALASKA AIR*", "FRONTIER AIR*", "SPIRIT AIR*", "HOTEL*", "MARRIOTT", "HILTON", "HYATT", "AIRBNB", "VRBO", "EXPEDIA", "BOOKING COM", "HERTZ", "ENTERPRISE RENT*", "AVIS", "BUDGET RENT*"]),
        new("LIFE_PERSONAL", Sign.Charge, ["SALON", "BARBER*", "SPA", "ULTA", "SEPHORA", "GREAT CLIPS", "SUPERCUTS", "NAIL*"]),
        new("LIFE_GIFTS", Sign.Charge, ["DONATION*", "CHURCH", "CHARITY", "GOFUNDME", "RED CROSS", "UNITED WAY"]),
        new("LIFE_EDUCATION", Sign.Charge, ["TUITION", "UNIVERSITY", "COLLEGE", "SCHOOL*", "UDEMY", "COURSERA"]),
        new("LIFE_PETS", Sign.Charge, ["PETSMART", "PETCO", "CHEWY", "VETERINAR*", "VET CLINIC", "ANIMAL HOSP*", "BANFIELD"]),
        new("LIFE_KIDS", Sign.Charge, ["DAYCARE", "CHILDCARE", "KINDERCARE", "BRIGHT HORIZONS", "TOYS"]),
        new("HOUSING_IMPROVE", Sign.Charge, ["HOME DEPOT", "HOMEDEPOT", "LOWES", "LOWE S", "ACE HARDWARE", "ACE HDWE", "HDWE", "HARDWARE", "MENARDS", "IKEA", "WAYFAIR", "PEST", "PLUMBING", "LANDSCAP*", "LAWN*", "POOL"]),
        new("LIFE_FEES", Sign.Charge, ["FEE", "FEES", "SERVICE CHARGE", "OVERDRAFT", "NSF", "INTEREST CHARGE", "FINANCE CHARGE", "LATE CHARGE"]),
        new("LIFE_CASH", Sign.Charge, ["ATM", "CASH WITHDRAWAL", "WITHDRAWAL"]),
        new("LIFE_SHOPPING", Sign.Charge, ["AMAZON*", "AMZN*", "BEST BUY", "BESTBUY", "TARGET", "ETSY", "EBAY", "PAYPAL", "KOHLS", "ROSS", "TJ MAXX", "TJMAXX", "MARSHALLS", "OLD NAVY", "OLDNAVY", "OLDNAVY COM", "BOOT BARN", "BURLINGTON", "NIKE", "APPLE STORE", "WALMART COM", "COSTCO COM", "DOLLAR TREE", "DOLLAR GENERAL", "FAMILY DOLLAR", "MICHAELS", "HOBBY LOBBY", "JOANN", "BED BATH", "MACYS", "NORDSTROM", "DILLARD*", "GAP", "ZARA", "SHEIN", "TEMU", "GAMESTOP", "STAPLES", "OFFICE DEPOT", "BARNES NOBLE", "DICKS SPORTING", "ACADEMY SPORTS", "REI"]),
    ];

    /// <summary>Returns a seeded category code, or null when no rule applies.</summary>
    public static string? Match(string description, long amountCents)
    {
        if (string.IsNullOrWhiteSpace(description) || amountCents == 0) return null;

        var text = Normalize(description);
        if (InitialBalanceDescriptions.Contains(text)) return Category.InitialBalanceCode;
        var hasPayment = PaymentWords.Any(w => Contains(text, w));

        foreach (var rule in Rules)
        {
            if (rule.Sign == Sign.Charge && amountCents > 0) continue;
            if (rule.Sign == Sign.Deposit && amountCents < 0) continue;
            if (rule.RequiresPayment && !hasPayment) continue;
            if (rule.Phrases.Any(p => Contains(text, p))) return rule.Code;
        }

        return null;
    }

    /// <summary>Uppercase, letters and digits only, single spaces, padded with a space on each side.</summary>
    public static string Normalize(string s)
    {
        var chars = s.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray();
        return " " + string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
    }

    private static bool Contains(string normalizedText, string phrase)
    {
        var prefix = phrase.EndsWith('*');
        var p = Normalize(prefix ? phrase[..^1] : phrase);
        return normalizedText.Contains(prefix ? p[..^1] : p, StringComparison.Ordinal);
    }
}
