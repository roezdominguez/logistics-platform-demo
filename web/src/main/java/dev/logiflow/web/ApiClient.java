package dev.logiflow.web;

import java.io.IOException;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.time.Duration;

/**
 * Cliente HTTP hacia la API. La web no tiene acceso a ninguna base de datos:
 * todo pasa por Nginx, que reparte las solicitudes entre las réplicas de la API.
 */
public final class ApiClient {

    public record Response(int status, String body, String instance) { }

    private static final HttpClient HTTP = HttpClient.newBuilder()
            .connectTimeout(Duration.ofSeconds(5))
            .build();

    private static final String BASE_URL = stripTrailingSlash(
            System.getenv().getOrDefault("API_BASE_URL", "http://localhost:8080/api"));

    private ApiClient() { }

    public static Response send(String method, String path, String bearer, String jsonBody)
            throws IOException, InterruptedException {
        HttpRequest.Builder request = HttpRequest.newBuilder(URI.create(BASE_URL + path))
                .timeout(Duration.ofSeconds(90))
                .header("Accept", "application/json");

        if (bearer != null) {
            request.header("Authorization", "Bearer " + bearer);
        }

        if (jsonBody == null) {
            request.method(method, HttpRequest.BodyPublishers.noBody());
        } else {
            request.header("Content-Type", "application/json");
            request.method(method, HttpRequest.BodyPublishers.ofString(jsonBody));
        }

        HttpResponse<String> response = HTTP.send(request.build(), HttpResponse.BodyHandlers.ofString());
        String instance = response.headers().firstValue("X-Instance").orElse("");
        return new Response(response.statusCode(), response.body(), instance);
    }

    static String stripTrailingSlash(String url) {
        return url.endsWith("/") ? url.substring(0, url.length() - 1) : url;
    }
}
