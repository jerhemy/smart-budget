using System.Data;

namespace SmartBudget.Infrastructure.Persistence;

    public interface IConnectionFactory
    {
        IDbConnection CreateOpenConnection();
    }

