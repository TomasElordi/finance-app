using api.DTOs;

namespace api.Services;

public interface ICreditCardService
{
    Task<List<CreditCardResponseDto>> GetCardsAsync(Guid userId);
    Task<CreditCardResponseDto> CreateCardAsync(Guid userId, CreditCardRequestDto request);
    Task<CreditCardResponseDto> UpdateCardAsync(Guid userId, Guid cardId, CreditCardRequestDto request);
    Task<bool> DeleteCardAsync(Guid userId, Guid cardId);
    Task<CardStatementPaidResponseDto> SetStatementPaidAsync(Guid userId, Guid cardId, int year, int month, bool paid);
    Task<List<CardStatementPaymentDto>> GetStatementPaymentsAsync(Guid userId, int year, int month);
    Task<CardStatementPaymentDto> RegisterPaymentAsync(Guid userId, Guid cardId, int year, int month, RegisterCardPaymentRequestDto request);
}
