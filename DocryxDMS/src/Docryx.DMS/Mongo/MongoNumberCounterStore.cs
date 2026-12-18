using Docryx.DMS.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Docryx.DMS.Mongo;

/// <summary>
/// <see cref="INumberCounterStore"/> on MongoDB. Every counter is one row updated with a single
/// atomic upsert, so concurrent writers never receive the same value.
/// </summary>
public sealed class MongoNumberCounterStore(MongoContext context) : INumberCounterStore
{
    /// <inheritdoc />
    public async Task<long> NextAsync(string series, string period, long startNumber, CancellationToken ct = default)
    {
        // last = max(last ?? 0, startNumber - 1) + 1, as one pipeline update.
        var pipeline = new EmptyPipelineDefinition<BsonDocument>()
            .AppendStage<BsonDocument, BsonDocument, BsonDocument>(new BsonDocument("$set", new BsonDocument
            {
                ["series"] = series,
                ["period"] = period,
                ["last"] = new BsonDocument("$add", new BsonArray
                {
                    new BsonDocument("$max", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$last", 0L }), startNumber - 1 }),
                    1L,
                }),
            }));

        var updated = await context.NumberCounters.FindOneAndUpdateAsync(
            Builders<BsonDocument>.Filter.Eq("_id", Key(series, period)),
            Builders<BsonDocument>.Update.Pipeline(pipeline),
            new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
            ct);

        return updated["last"].ToInt64();
    }

    /// <inheritdoc />
    public async Task<long?> GetLastAsync(string series, string period, CancellationToken ct = default)
    {
        var row = await context.NumberCounters.Find(Builders<BsonDocument>.Filter.Eq("_id", Key(series, period))).FirstOrDefaultAsync(ct);
        return row?["last"].ToInt64();
    }

    internal static string Key(string series, string period) => $"{series}|{period}";
}
