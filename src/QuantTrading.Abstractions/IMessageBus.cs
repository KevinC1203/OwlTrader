namespace QuantTrading.Abstractions;

public interface IMessageBus
{
    void Publish<T>(T message)
        where T : notnull;

    IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull;

    void Send<T>(T command)
        where T : notnull;
}