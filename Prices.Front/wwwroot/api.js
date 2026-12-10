// Запрос к API из браузера: cookie входа отправляются автоматически.
export async function request(method, path, value) {
    const options = { method, headers: { Accept: "application/json" } };
    if (value != null) {
        options.headers["Content-Type"] = "application/json";
        options.body = JSON.stringify(value);
    }

    const response = await fetch(path, options);
    const bytes = await response.arrayBuffer();
    return {
        status: response.status,
        body: bytes.byteLength > 0 ? DotNet.createJSStreamReference(bytes) : null
    };
}
