using System;
using System.Collections.Generic;
using System.Text;

namespace SmartBudget.Domain.Transactions;



public class RecurringTransaction
{
    public long? Id { get; init; }

    public long AccountId { get; init; }

    public required string Description { get; init; }

    public string? Memo { get; init; }

    public long AmountCents { get; init; }

    public FrequencyType Frequency { get; init; } // e.g. "Monthly", "Weekly"
    public int Interval { get; init; } // e.g. every 1 month, every 2 weeks
    public DayOfWeek? DayOfWeek { get; init; } // for weekly frequency
    public int? DayOfMonth { get; init; } // for monthly frequency

    public DateOnly StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public bool IsActive { get; init; }

    public DateTime Created { get; init; }

}
