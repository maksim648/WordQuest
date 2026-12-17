using Dapper;
using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;

namespace WordQuest.Infrastructure.Data.Repositories;

public sealed class DeckRepository : IDeckRepository
{
    private readonly IDbConnectionFactory _db;
    public DeckRepository(IDbConnectionFactory db) => _db = db;

    public IReadOnlyList<Deck> GetAllByProfile(int profileId)
    {
        using var c = _db.Open();
        return c.Query<Deck>("SELECT * FROM Deck WHERE ProfileId=@profileId ORDER BY IsArchived, Name COLLATE NOCASE, Id", new { profileId }).ToList();
    }

    public IReadOnlyList<Deck> GetByProfile(int profileId, bool includeArchived = false)
    {
        using var c = _db.Open();
        var sql = includeArchived
            ? "SELECT * FROM Deck WHERE ProfileId=@profileId ORDER BY Name COLLATE NOCASE, Id"
            : "SELECT * FROM Deck WHERE ProfileId=@profileId AND IsArchived=0 ORDER BY Name COLLATE NOCASE, Id";
        return c.Query<Deck>(sql, new { profileId }).ToList();
    }

    public Deck? Get(int id)
    {
        using var c = _db.Open();
        return c.QuerySingleOrDefault<Deck>("SELECT * FROM Deck WHERE Id=@id", new { id });
    }

    public int Create(Deck deck)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO Deck (ProfileId, Name, Description, SourceLang, TargetLang, IsArchived, ParentId, CreatedAt)
            VALUES (@ProfileId, @Name, @Description, @SourceLang, @TargetLang, @IsArchived, @ParentId, @CreatedAt);
            SELECT last_insert_rowid();
            """;
        var id = c.ExecuteScalar<int>(sql, deck);
        deck.Id = id;
        return id;
    }

    public void Update(Deck deck)
    {
        using var c = _db.Open();
        const string sql = """
            UPDATE Deck SET Name=@Name, Description=@Description, SourceLang=@SourceLang, TargetLang=@TargetLang,
                IsArchived=@IsArchived, ParentId=@ParentId WHERE Id=@Id
            """;
        c.Execute(sql, deck);
    }

    public void Delete(int id)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM Deck WHERE Id=@id", new { id });
    }

    public int CountByProfile(int profileId)
    {
        using var c = _db.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM Deck WHERE ProfileId=@profileId", new { profileId });
    }
}
