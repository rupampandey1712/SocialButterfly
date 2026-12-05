pm.test("Anonymous caller cannot open the admin API", () => pm.response.to.have.status(401));
pm.test("Response prevents MIME sniffing", () => pm.expect(pm.response.headers.get("X-Content-Type-Options")).to.eql("nosniff"));
pm.test("Response prevents framing", () => pm.expect(pm.response.headers.get("X-Frame-Options")).to.eql("DENY"));
pm.test("API response cannot be stored in a shared cache", () => pm.expect(pm.response.headers.get("Cache-Control")).to.include("private, no-store"));
