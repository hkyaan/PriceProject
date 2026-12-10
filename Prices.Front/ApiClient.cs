using System.Text.Json;
using Microsoft.JSInterop;

namespace Prices.Front;

/// <summary>
/// Клиент API для компонентов Blazor. Запросы идут через fetch в браузере,
/// поэтому к ним применяются cookie входа и проверка ролей на сервере.
/// </summary>
public sealed class ApiClient(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? module;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<T> GetAsync<T>(string path) => ReadAsync<T>("GET", path, null);
    public Task<T> PostAsync<T>(string path, object? value = null) => ReadAsync<T>("POST", path, value);

    public async Task SendAsync(string method, string path, object? value = null) =>
        await RequestAsync(method, path, value);

    private async Task<T> ReadAsync<T>(string method, string path, object? value)
    {
        var body = await RequestAsync(method, path, value);
        return JsonSerializer.Deserialize<T>(body, JsonOptions)!;
    }

    private async Task<string> RequestAsync(string method, string path, object? value)
    {
        try
        {
            return await RequestCoreAsync(method, path, value);
        }
        catch (OperationCanceledException error)
        {
            var message = method == "GET"
                ? "Загрузка прервалась. Повторите запрос или обновите страницу."
                : "Ответ не получен. Обновите страницу и проверьте результат операции.";
            throw new InvalidOperationException(message, error);
        }
        catch (JSDisconnectedException error)
        {
            throw new InvalidOperationException("Связь со страницей потеряна. Обновите страницу.", error);
        }
    }

    private async Task<string> RequestCoreAsync(string method, string path, object? value)
    {
        var api = await GetModuleAsync();
        var response = await api.InvokeAsync<ApiResponse>("request", method, path, value);
        await using var bodyReference = response.Body;
        var body = "";
        if (bodyReference is not null)
        {
            await using var stream = await bodyReference.OpenReadStreamAsync(maxAllowedSize: 16 * 1024 * 1024);
            using var reader = new StreamReader(stream);
            body = await reader.ReadToEndAsync();
        }
        if (response.Status is >= 200 and < 300) return body;

        var message = response.Status switch
        {
            400 => ReadError(body) ?? "Проверьте введённые значения.",
            401 => "Сеанс завершён. Войдите снова.",
            403 => "У вас нет доступа к этой операции.",
            404 => ReadError(body) ?? "Запись больше недоступна.",
            409 => ReadError(body) ?? "Конфликт данных.",
            413 => "Файл слишком большой.",
            422 => ReadError(body) ?? "Не удалось обработать данные.",
            _ => "Не удалось выполнить запрос."
        };
        throw new InvalidOperationException(message);
    }

    private async Task<IJSObjectReference> GetModuleAsync()
    {
        var import = module ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/Prices.Front/api.js").AsTask();
        try
        {
            return await import;
        }
        catch
        {
            if (ReferenceEquals(module, import)) module = null;
            throw;
        }
    }

    /// <summary>Достаёт текст ошибки из ответа: строка, ProblemDetails.detail или первая ошибка валидации.</summary>
    private static string? ReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.String) return root.GetString();
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                foreach (var field in errors.EnumerateObject())
                    if (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() > 0)
                        return field.Value[0].GetString();
            if (root.TryGetProperty("detail", out var detail)) return detail.GetString();
        }
        catch (JsonException) { return body.Length is > 0 and < 300 ? body : null; }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        var import = module;
        module = null;
        if (import is null) return;
        try { await (await import).DisposeAsync(); }
        catch (Exception error) when (error is OperationCanceledException or JSException or JSDisconnectedException) { }
    }

    private sealed record ApiResponse(int Status, IJSStreamReference? Body);
}
