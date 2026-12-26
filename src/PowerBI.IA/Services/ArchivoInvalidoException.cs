namespace PowerBI.IA.Services;

public sealed class ArchivoInvalidoException(string message, Exception? inner = null) : IOException(message, inner);
