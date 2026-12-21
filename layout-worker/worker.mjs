// Legacy clients fall back to local placement on non-2xx. No request parsing,
// upstream calls or credentials. Current clients connect directly to Google.
export default {
  fetch() {
    return new Response("Shared layout service retired. Use local placement or configure a personal API key.", {
      status: 410, headers: {"Cache-Control":"no-store","Content-Type":"text/plain; charset=utf-8"}
    });
  }
};
