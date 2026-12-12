namespace AisGpo.Api.Contracts.Documents;

/// <summary>
/// Запрос на формирование заявления
/// о переводе между проектными группами.
/// </summary>
public sealed record GenerateTransferDocumentRequest(
    long TargetProjectId,
    string? Reason);