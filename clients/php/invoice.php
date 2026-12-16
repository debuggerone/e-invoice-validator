<?php
function invoiceRequest(string $base, string $token, string $operation, string $body = '',
                        string $media = 'application/xml', array $path = [], array $query = [],
                        bool $background = false, float $timeout = 30): array {
    $operations = require __DIR__.'/operations.php';
    [$method, $route] = $operations[$operation] ?? throw new InvalidArgumentException('Operation');
    $route = preg_replace_callback('/\{(\w+)\}/', fn($m) =>
        rawurlencode($path[$m[1]] ?? throw new InvalidArgumentException('Path')), $route);
    if (preg_match('/[\r\n]/', $token.$media)) throw new InvalidArgumentException('Header');
    $headers = ["Authorization: Bearer $token", "Content-Type: $media", "Connection: close"];
    if ($background) $headers[] = 'Prefer: respond-async';
    $options = stream_context_create(['http' => ['method' => $method, 'header' => $headers,
        'content' => $body, 'timeout' => $timeout, 'follow_location' => 0, 'ignore_errors' => true]]);
    $pairs = [];
    foreach ($query as $key => $values)
        foreach ((array)$values as $value) $pairs[] = rawurlencode($key).'='.rawurlencode((string)$value);
    $stream = fopen(rtrim($base, '/').$route.($pairs ? '?'.implode('&', $pairs) : ''), 'rb', false, $options);
    if (!$stream) throw new RuntimeException('Request failed');
    $lines = stream_get_meta_data($stream)['wrapper_data'];
    return [(int)explode(' ', $lines[0])[1], $stream, $lines];
}

function invoiceRows(array $response): Generator {
    [$status, $stream, $headers] = $response;
    try {
        if ($status !== 200 || stripos(implode("\n", $headers), 'application/x-ndjson') === false)
            throw new RuntimeException(stream_get_contents($stream), $status);
        while (($line = fgets($stream)) !== false) yield json_decode($line, true, flags: JSON_THROW_ON_ERROR);
        if (!feof($stream)) throw new RuntimeException('Stream interrupted');
    } finally { fclose($stream); }
}
