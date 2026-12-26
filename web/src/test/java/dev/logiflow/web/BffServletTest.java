package dev.logiflow.web;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.junit.jupiter.api.Test;

class BffServletTest {

    @ParameterizedTest
    @ValueSource(strings = {
        "/dashboard", "/shipments", "/shipments/LF-000001", "/jobs", "/jobs/stats", "/jobs/types",
        "/ai/chat", "/ai/conversations/0b9f8c3e-6a1d-4f7e-9c2a-1234567890ab", "/sync", "/auth/me"
    })
    void allows_known_api_routes(String path) {
        assertTrue(BffServlet.ALLOWED.matcher(path).matches(), path);
    }

    @ParameterizedTest
    @ValueSource(strings = {
        "", "/", "/auth/login", "/health", "/shipments/../auth/login", "/jobs/../../admin",
        "/shipments/LF-1/events", "//dashboard", "/dashboard?x=1", "/ai/conversations/not-a-guid"
    })
    void rejects_unknown_or_traversal_routes(String path) {
        assertFalse(BffServlet.ALLOWED.matcher(path).matches(), path);
    }

    @Test
    void strips_trailing_slash_from_base_url() {
        assertEquals("http://nginx/api", ApiClient.stripTrailingSlash("http://nginx/api/"));
        assertEquals("http://nginx/api", ApiClient.stripTrailingSlash("http://nginx/api"));
    }
}
