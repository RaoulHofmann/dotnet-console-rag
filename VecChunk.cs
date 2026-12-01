using Microsoft.Extensions.VectorData;

namespace LocalFileRAG;

public sealed class VecChunk
{
    [VectorStoreKey] public string Id { get; set; } = "";

    [VectorStoreData(IsIndexed = true)] public string FileName { get; set; } = "";

    [VectorStoreData] public long LastModified { get; set; }

    [VectorStoreData] public string Content { get; set; } = "";

    [VectorStoreVector(384, DistanceFunction = DistanceFunction.CosineDistance)]
    public ReadOnlyMemory<float> Embedding { get; set; }
}