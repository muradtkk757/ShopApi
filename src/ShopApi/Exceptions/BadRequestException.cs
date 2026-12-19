namespace ShopApi.Exceptions;

public sealed class BadRequestException(string message) : Exception(message);
