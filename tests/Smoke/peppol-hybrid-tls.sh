#!/usr/bin/env bash
# Exercises the negotiated TLS group, both peers' ML-DSA certificates and downgrade rejection in CI.
set -euo pipefail
umask 077
work="$PWD/var/ci/hybrid-tls"
mkdir -p "$work"
cd "$work"
prefix="$work/provider"
mkdir -p "$prefix"
curl --fail --location --silent --show-error --proto '=https' --proto-redir '=https' -o openssl.tar.gz https://github.com/openssl/openssl/releases/download/openssl-4.1.1/openssl-4.1.1.tar.gz
curl --fail --location --silent --show-error --proto '=https' --proto-redir '=https' -o curl.tar.xz https://github.com/curl/curl/releases/download/curl-8_23_0/curl-8.23.0.tar.xz
sha256sum --check <<'HASHES'
cb6a1080edd2f71fd0cf785d57df479fe67998aa166151f407cb50e50db8fc62  openssl.tar.gz
8dadd7d2536a314f982ad05a651b713f426bf7d02cc2c76cffb9796f2218e6c5  curl.tar.xz
HASHES
tar xf openssl.tar.gz
tar xf curl.tar.xz
(cd openssl-4.1.1 && ./Configure --prefix="$prefix" --libdir=lib no-tests shared && make -j"$(nproc)" && make install_sw) >build-openssl.log 2>&1 || { tail -60 build-openssl.log; exit 1; }
export LD_LIBRARY_PATH="$prefix/lib" PKG_CONFIG_PATH="$prefix/lib/pkgconfig"
(cd curl-8.23.0 && ./configure --prefix="$prefix" --with-openssl="$prefix" --disable-manual --without-libpsl --without-libidn2 && make -j"$(nproc)" && make install) >build-curl.log 2>&1 || { tail -60 build-curl.log; exit 1; }
# install_sw installs the binaries and libraries. Supply the certificate
# request configuration explicitly so the test uses its own private test CA.
export OPENSSL_CONF="$work/openssl.cnf"
cat > "$OPENSSL_CONF" <<'CONFIG'
[req]
distinguished_name = local_subject
prompt = no

[local_subject]
CN = local-test
CONFIG
ssl="$prefix/bin/openssl"
client="$prefix/bin/curl"
"$ssl" req -x509 -newkey ML-DSA-65 -nodes -subj /CN=Local-Test-CA -keyout ca.key -out ca.pem -days 1 -addext basicConstraints=critical,CA:TRUE -addext keyUsage=critical,keyCertSign,cRLSign
for role in server client; do
  "$ssl" req -new -newkey ML-DSA-65 -nodes -subj "/CN=$role" -keyout "$role.key" -out "$role.csr"
  printf 'basicConstraints=critical,CA:FALSE\nkeyUsage=critical,digitalSignature\nextendedKeyUsage=%sAuth\n' "$role" > "$role.ext"
  if [[ "$role" == server ]]; then echo 'subjectAltName=DNS:localhost' >> "$role.ext"; fi
  "$ssl" x509 -req -in "$role.csr" -CA ca.pem -CAkey ca.key -set_serial "$([[ $role == server ]] && echo 2 || echo 3)" -days 1 -extfile "$role.ext" -out "$role.pem"
done
pin=$("$ssl" x509 -in server.pem -pubkey -noout | "$ssl" pkey -pubin -outform DER | "$ssl" dgst -sha256 -binary | "$ssl" base64 -A)
"$ssl" s_server -accept 127.0.0.1:18443 -cert server.pem -key server.key -CAfile ca.pem -Verify 1 -verify_return_error -tls1_3 -groups X25519MLKEM768 -sigalgs mldsa65 -www >server.log 2>&1 &
server_pid=$!
trap 'kill "$server_pid" 2>/dev/null || true' EXIT
args=(--disable --noproxy '*' --silent --show-error --max-time 8 --tlsv1.3 --tls-max 1.3 --cacert ca.pem --pinnedpubkey "sha256//$pin" --cert client.pem --key client.key)
url=https://localhost:18443/
"$client" "${args[@]}" --retry 5 --retry-connrefused --retry-delay 1 --curves X25519MLKEM768 --sigalgs mldsa65 "$url" > negotiation.html
for change in group signature pin; do
  case "$change" in
    group) options=(--curves X25519 --sigalgs mldsa65);;
    signature) options=(--curves X25519MLKEM768 --sigalgs rsa_pss_rsae_sha256);;
    pin) options=(--curves X25519MLKEM768 --sigalgs mldsa65 --pinnedpubkey sha256//AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=);;
  esac
  if "$client" "${args[@]}" "${options[@]}" "$url" >/dev/null 2>&1; then echo "Accepted invalid $change" >&2; exit 1; fi
done
"$client" "${args[@]}" --curves X25519MLKEM768 --sigalgs mldsa65 "$url" >/dev/null
