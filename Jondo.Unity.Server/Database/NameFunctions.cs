using Jondo.Unity.Core;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Database;

/// <summary>
/// What <see cref="NameLetters"/> says of two names, for the queries of a connection. SQLite works a function of the
/// parameter out once for the whole query, and that of the column for each row.
/// </summary>
internal static class NameFunctions
{
    /// <summary>For a WHERE: the column Name and the parameter $name are the same name, whatever the case.</summary>
    public const string Same = "name_fold(Name) = name_fold($name)";

    /// <summary>For a WHERE: whoever has the name of the column Name has taken that of $name too.</summary>
    public const string Alike = "(name_fold(Name) = name_fold($name) OR name_look(Name) = name_look($name))";

    public static SqliteConnection WithNames(this SqliteConnection connection)
    {
        connection.CreateFunction("name_fold", (string? name) => name is null ? null : NameLetters.Fold(name), isDeterministic: true);
        connection.CreateFunction("name_look", (string? name) => name is null ? null : NameLetters.Look(name), isDeterministic: true);
        return connection;
    }
}
