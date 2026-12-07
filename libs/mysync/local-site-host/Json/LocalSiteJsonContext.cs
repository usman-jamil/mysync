using System.Text.Json.Serialization;

namespace MySync.LocalSiteHost.Json;

/// <summary>Every request and response type of the local site, source-generated (no reflection-based JSON).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(ErrorEnvelope))]
[JsonSerializable(typeof(AcceptedDto))]
[JsonSerializable(typeof(StateDto))]
[JsonSerializable(typeof(JobEventDto))]
[JsonSerializable(typeof(PhaseEventDto))]
[JsonSerializable(typeof(PlannedEventDto))]
[JsonSerializable(typeof(ProgressEventDto))]
[JsonSerializable(typeof(FileEventDto))]
[JsonSerializable(typeof(ChangedEventDto))]
[JsonSerializable(typeof(PublicationListDto))]
[JsonSerializable(typeof(NoteListDto))]
[JsonSerializable(typeof(NoteAddedDto))]
[JsonSerializable(typeof(NoteDeletedDto))]
[JsonSerializable(typeof(DiffDto))]
[JsonSerializable(typeof(SyncRequest))]
[JsonSerializable(typeof(ResolveRequest))]
[JsonSerializable(typeof(PushRequest))]
[JsonSerializable(typeof(PublishRequest))]
[JsonSerializable(typeof(UnpublishRequest))]
[JsonSerializable(typeof(NoteAddRequest))]
[JsonSerializable(typeof(NoteDeleteRequest))]
internal sealed partial class LocalSiteJsonContext : JsonSerializerContext;
