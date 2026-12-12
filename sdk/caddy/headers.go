package stylobot

import (
	"crypto/tls"
	"net"
	"net/http"
	"strings"

	"github.com/caddyserver/caddy/v2/modules/caddyhttp"
	sb "github.com/scottgal/stylobot-go"
)

// ExtractIP uses Caddy's trusted-proxy resolution or the socket peer.
func ExtractIP(r *http.Request) string {
	if clientIP, ok := caddyhttp.GetVar(r.Context(), caddyhttp.ClientIPVarKey).(string); ok && net.ParseIP(clientIP) != nil {
		return clientIP
	}
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		return r.RemoteAddr
	}
	return host
}

// ExtractHeaders returns a lowercase-keyed copy of the request headers.
func ExtractHeaders(r *http.Request) map[string]string {
	out := make(map[string]string, len(r.Header))
	for k, v := range r.Header {
		name := strings.ToLower(k)
		switch name {
		case "x-ja3-hash", "x-ja3-string", "x-ja4", "x-ja4-fingerprint", "x-ja4-hash",
			"x-client-tls-version", "x-tls-protocol", "x-client-tls-cipher", "x-tls-cipher",
			"x-client-tls-ext-sha1", "x-client-http-version", "sb-http-version", "x-client-asn":
			continue
		default:
			out[name] = strings.Join(v, ", ")
		}
	}
	return out
}

// ExtractTLS returns the TLS fingerprint metadata for the request, or nil when
// the request did not arrive over TLS. A trusted server-side module may supply
// JA3 and JA4 via the stylobot.ja3 and stylobot.ja4 Caddy request variables.
func ExtractTLS(r *http.Request) *sb.TLSInfo {
	if r.TLS == nil {
		return nil
	}
	info := &sb.TLSInfo{
		Version: tlsVersionString(r.TLS.Version),
		Cipher:  tls.CipherSuiteName(r.TLS.CipherSuite),
	}
	info.JA3, _ = caddyhttp.GetVar(r.Context(), "stylobot.ja3").(string)
	info.JA4, _ = caddyhttp.GetVar(r.Context(), "stylobot.ja4").(string)
	return info
}

func tlsVersionString(v uint16) string {
	switch v {
	case tls.VersionTLS13:
		return "TLSv1.3"
	case tls.VersionTLS12:
		return "TLSv1.2"
	case tls.VersionTLS11:
		return "TLSv1.1"
	case tls.VersionTLS10:
		return "TLSv1.0"
	case tls.VersionSSL30:
		return "SSLv3"
	default:
		return ""
	}
}
