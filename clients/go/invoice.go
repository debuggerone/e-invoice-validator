package invoice

import (
    "bytes"
    "context"
    "encoding/json"
    "fmt"
    "io"
    "net/http"
    "net/url"
    "strings"
)

func Request(ctx context.Context, base, token, operation string, body []byte, media string,
    path map[string]string, query url.Values, background bool) (*http.Response, error) {
    op, ok := operations[operation]
    if !ok { return nil, fmt.Errorf("unknown operation") }
    route := op[1]
    for k, v := range path { route = strings.ReplaceAll(route, "{"+k+"}", url.PathEscape(v)) }
    if strings.Contains(route, "{") { return nil, fmt.Errorf("missing path parameter") }
    if len(query) > 0 { route += "?" + query.Encode() }
    req, err := http.NewRequestWithContext(ctx, op[0], strings.TrimRight(base, "/")+route, bytes.NewReader(body))
    if err != nil { return nil, err }
    req.Header.Set("Authorization", "Bearer "+token)
    req.Header.Set("Content-Type", media)
    if background { req.Header.Set("Prefer", "respond-async") }
    client := http.Client{CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
    return client.Do(req)
}

func Rows(response *http.Response, consume func(map[string]any) error) error {
    defer response.Body.Close()
    if response.StatusCode != 200 || !strings.HasPrefix(response.Header.Get("Content-Type"), "application/x-ndjson") {
        data, err := io.ReadAll(response.Body)
        if err != nil { return err }
        return fmt.Errorf("HTTP %d: %s", response.StatusCode, data)
    }
    decoder := json.NewDecoder(response.Body)
    for {
        var row map[string]any
        if err := decoder.Decode(&row); err != nil {
            if err == io.EOF { return nil }
            return err
        }
        if err := consume(row); err != nil { return err }
    }
}
