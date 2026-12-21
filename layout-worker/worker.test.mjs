import test from "node:test";
import assert from "node:assert/strict";
import worker from "./worker.mjs";
test("old clients always receive Gone without a Gemini request", async () => {
  for (const method of ["POST","GET","OPTIONS"]) {
    const response=await worker.fetch(new Request("https://example.org/v1/slot",{method}),{});
    assert.equal(response.status,410);
    assert.equal(response.headers.get("cache-control"),"no-store");
  }
});
