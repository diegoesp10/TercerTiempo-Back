using System.Threading.Channels;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Email;

namespace TercerTiempo.Infrastructure.Email;

// La cola de correos: los handlers encolan y vuelven al momento; EmailOutboxWorker los manda por detrás. Vive en memoria:
// lo que quede sin mandar al apagar la API se pierde (un enlace se puede volver a pedir).
internal sealed class EmailOutbox : IEmailOutbox
{
    private readonly EmailOptions _options;
    private readonly Channel<EmailMessage> _queue;

    public EmailOutbox(IOptions<EmailOptions> options)
    {
        _options = options.Value;
        Problem = _options.Problem();
        _queue = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(Math.Max(10, _options.QueueCapacity))
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
    }

    // Por qué no sale ningún correo (null si salen): lo cuenta el registro al arrancar.
    public string? Problem { get; }

    public bool Available => Problem is null;

    public ChannelReader<EmailMessage> Reader => _queue.Reader;

    // Con FullMode = Wait, TryWrite no espera: con la cola llena devuelve false.
    public bool Enqueue(EmailMessage message) => Available && _queue.Writer.TryWrite(message);

    public string WebLink(string pathAndFragment) => _options.WebUrl.Trim().TrimEnd('/') + pathAndFragment;
}
