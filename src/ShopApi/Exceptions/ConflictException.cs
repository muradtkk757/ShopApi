namespace ShopApi.Exceptions;

public sealed class ConflictException(string message) : Exception(message);
