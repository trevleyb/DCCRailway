// The .NET runtime will not start without crypto.subtle, and a browser leaves crypto.subtle out of a page it counts as not
// secure: one opened over plain http from an address other than this machine's own, as a phone or another computer on the
// layout's network opens the app (http://192.168.1.20:8081/). The runtime uses it only for a SHA-256 digest that names its
// download cache. So on such a page, and only there, this gives crypto.subtle a digest for SHA-256 alone; anything else asked
// of it is refused, never pretended. Loaded before _framework/blazor.webassembly.js in both apps' index.html.
(function () {
    "use strict";
    var c = globalThis.crypto;
    if (globalThis.isSecureContext || !c || typeof c.subtle === "object") return;

    var K = new Uint32Array([
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    ]);

    function rotr(x, n) { return (x >>> n) | (x << (32 - n)); }

    // SHA-256 of a byte array (FIPS 180-4), as an ArrayBuffer of 32 bytes.
    function sha256(bytes) {
        var bitLength = bytes.length * 8;
        var padded = new Uint8Array(((bytes.length + 9 + 63) >> 6) << 6);
        padded.set(bytes);
        padded[bytes.length] = 0x80;
        var view = new DataView(padded.buffer);
        view.setUint32(padded.length - 8, Math.floor(bitLength / 0x100000000));
        view.setUint32(padded.length - 4, bitLength >>> 0);
        var h = new Uint32Array([0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19]);
        var w = new Uint32Array(64);
        for (var offset = 0; offset < padded.length; offset += 64) {
            for (var i = 0; i < 16; i++) w[i] = view.getUint32(offset + i * 4);
            for (i = 16; i < 64; i++) {
                var s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >>> 3);
                var s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >>> 10);
                w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
            }
            var a = h[0], b = h[1], cc = h[2], d = h[3], e = h[4], f = h[5], g = h[6], hh = h[7];
            for (i = 0; i < 64; i++) {
                var t1 = (hh + (rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25)) + ((e & f) ^ (~e & g)) + K[i] + w[i]) >>> 0;
                var t2 = ((rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22)) + ((a & b) ^ (a & cc) ^ (b & cc))) >>> 0;
                hh = g; g = f; f = e; e = (d + t1) >>> 0; d = cc; cc = b; b = a; a = (t1 + t2) >>> 0;
            }
            h[0] = (h[0] + a) >>> 0; h[1] = (h[1] + b) >>> 0; h[2] = (h[2] + cc) >>> 0; h[3] = (h[3] + d) >>> 0;
            h[4] = (h[4] + e) >>> 0; h[5] = (h[5] + f) >>> 0; h[6] = (h[6] + g) >>> 0; h[7] = (h[7] + hh) >>> 0;
        }
        var out = new DataView(new ArrayBuffer(32));
        for (i = 0; i < 8; i++) out.setUint32(i * 4, h[i]);
        return out.buffer;
    }

    function bytesOf(data) {
        if (data instanceof ArrayBuffer) return new Uint8Array(data);
        if (ArrayBuffer.isView(data)) return new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
        throw new TypeError("digest takes an ArrayBuffer or a view of one");
    }

    function refused(what) {
        return Promise.reject(new Error(what + " is not available on a page that is not secure (open the app over https or from this machine)"));
    }

    var subtle = {
        digest: function (algorithm, data) {
            var name = typeof algorithm === "string" ? algorithm : algorithm && algorithm.name;
            if (String(name).toUpperCase() !== "SHA-256") return refused("crypto.subtle.digest(" + name + ")");
            try {
                return Promise.resolve(sha256(bytesOf(data)));
            } catch (error) {
                return Promise.reject(error);
            }
        }
    };
    ["encrypt", "decrypt", "sign", "verify", "generateKey", "deriveKey", "deriveBits", "importKey", "exportKey", "wrapKey", "unwrapKey"]
        .forEach(function (method) { subtle[method] = function () { return refused("crypto.subtle." + method); }; });
    Object.defineProperty(c, "subtle", { value: subtle, configurable: true, enumerable: true });
})();
