using Auth0.OidcClient.Tokens;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Auth0.OidcClient.Core.UnitTests.Tokens
{
    /// <summary>
    /// A tenant can publish keys the SDK cannot use (for example ML-DSA keys, JWK key type "AKP", or key types it does not know)
    /// next to its RSA key. An RS256 ID token has to keep verifying, and a tampered one has to keep being rejected, whatever
    /// the order of the keys in the JWKS and whether the token carries a "kid".
    /// </summary>
    public class JwksWithUnknownKeyTypesTests
    {
        private const string Issuer = "https://tokens-test.auth0.com/";
        private const string Audience = "tokens-test-123";
        private const string RsaKeyId = "rsa1";

        private static readonly RSA Rsa = RSA.Create(2048);

        public static IEnumerable<object[]> KeyOrders() => new[]
        {
            new object[] { "rsa,akp,unknown" },
            new object[] { "akp,rsa,unknown" },
            new object[] { "unknown,akp,rsa" },
            new object[] { "akp,unknown,rsa" },
        };

        [Theory]
        [MemberData(nameof(KeyOrders))]
        public void VerifiesRs256TokenWithKid(string order)
        {
            var verifier = new AsymmetricSignatureVerifier(JwksWith(order));

            var verified = verifier.VerifySignature(Rs256Token(withKid: true));

            Assert.Equal("RS256", verified.SignatureAlgorithm);
        }

        [Theory]
        [MemberData(nameof(KeyOrders))]
        public void VerifiesRs256TokenWithoutKid(string order)
        {
            var verifier = new AsymmetricSignatureVerifier(JwksWith(order));

            var verified = verifier.VerifySignature(Rs256Token(withKid: false));

            Assert.Equal("RS256", verified.SignatureAlgorithm);
        }

        [Theory]
        [MemberData(nameof(KeyOrders))]
        public void RejectsTamperedRs256TokenWithKid(string order)
        {
            var verifier = new AsymmetricSignatureVerifier(JwksWith(order));

            var ex = Assert.Throws<IdTokenValidationException>(() => verifier.VerifySignature(Tamper(Rs256Token(withKid: true))));

            Assert.Equal("Invalid token signature.", ex.Message);
        }

        [Theory]
        [MemberData(nameof(KeyOrders))]
        public void RejectsTamperedRs256TokenWithoutKid(string order)
        {
            var verifier = new AsymmetricSignatureVerifier(JwksWith(order));

            Assert.Throws<IdTokenValidationException>(() => verifier.VerifySignature(Tamper(Rs256Token(withKid: false))));
        }

        private static IList<JsonWebKey> JwksWith(string order)
        {
            var parameters = Rsa.ExportParameters(false);
            var rsaKey = new Dictionary<string, object>
            {
                ["kty"] = "RSA", ["use"] = "sig", ["alg"] = "RS256", ["kid"] = RsaKeyId,
                ["n"] = Base64UrlEncoder.Encode(parameters.Modulus), ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
            };
            // Not a real public key: the key is only parsed and never used to verify, as the token is RS256.
            var akpKey = new Dictionary<string, object>
            {
                ["kty"] = "AKP", ["use"] = "sig", ["alg"] = "ML-DSA-65", ["kid"] = "mldsa1",
                ["pub"] = Base64UrlEncoder.Encode(new byte[1952]),
            };
            var unknownKey = new Dictionary<string, object>
            {
                ["kty"] = "XYZ", ["use"] = "sig", ["alg"] = "FOO", ["kid"] = "unknown1",
            };

            var keys = order.Split(',').Select(name => name switch
            {
                "rsa" => rsaKey,
                "akp" => akpKey,
                _ => unknownKey,
            }).ToList();

            return new JsonWebKeySet(JsonSerializer.Serialize(new { keys })).Keys;
        }

        private static string Rs256Token(bool withKid)
        {
            var key = new RsaSecurityKey(Rsa);
            if (withKid)
                key.KeyId = RsaKeyId;

            return new JwtTokenFactory(key, SecurityAlgorithms.RsaSha256).GenerateToken(Issuer, Audience, "test_sub");
        }

        private static string Tamper(string token)
        {
            var parts = token.Split('.');
            parts[2] = (parts[2][0] == 'A' ? 'B' : 'A') + parts[2].Substring(1);
            return string.Join(".", parts);
        }
    }
}
