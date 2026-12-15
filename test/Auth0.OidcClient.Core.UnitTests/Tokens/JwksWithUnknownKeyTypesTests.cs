using Auth0.OidcClient.Tokens;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Auth0.OidcClient.Core.UnitTests.Tokens
{
    /// <summary>
    /// A tenant can publish keys the SDK cannot use (for example ML-DSA keys, JWK key type "AKP", or key types it does not know)
    /// next to its RSA key. An RS256 ID token has to keep verifying, and a tampered one has to keep being rejected, whatever
    /// the order of the keys in the JWKS and whether the token carries a "kid".
    ///
    /// The key set goes through the code path of login and refresh: <see cref="IdTokenValidator"/> fetches the discovery document
    /// and the JWKS over a fake HTTP handler, and Microsoft.IdentityModel parses them.
    ///
    /// When the runtime supports ML-DSA, the "AKP" key is a real ML-DSA-65 public key, so the key is resolved by
    /// Microsoft.IdentityModel. Otherwise it is a placeholder of the right length that Microsoft.IdentityModel cannot load.
    /// </summary>
    public class JwksWithUnknownKeyTypesTests
    {
        private const string Issuer = "https://tokens-test.auth0.com/";
        private const string Audience = "tokens-test-123";
        private const string RsaKeyId = "rsa1";
        private const string AkpWithoutKidFirst = "akp-no-kid,rsa,unknown";

        private static readonly RSA Rsa = RSA.Create(2048);
        private static readonly byte[] AkpPublicKey = CreateAkpPublicKey();

        public static IEnumerable<object[]> Layouts() => new[]
        {
            new object[] { "rsa" },
            new object[] { "rsa,akp,unknown" },
            new object[] { "akp,rsa,unknown" },
            new object[] { "unknown,akp,rsa" },
            new object[] { AkpWithoutKidFirst },
            new object[] { "rsa,akp-no-kid,unknown" },
        };

        [Theory]
        [MemberData(nameof(Layouts))]
        public async Task AcceptsRs256TokenWithKid(string layout)
        {
            await Validate(layout, Rs256Token(withKid: true));
        }

        [Theory]
        [MemberData(nameof(Layouts))]
        public async Task AcceptsRs256TokenWithoutKid(string layout)
        {
            await Validate(layout, Rs256Token(withKid: false));
        }

        [Theory]
        [MemberData(nameof(Layouts))]
        public async Task RejectsTamperedRs256TokenWithKid(string layout)
        {
            var token = Tamper(Rs256Token(withKid: true));

            if (layout == AkpWithoutKidFirst)
            {
                // Microsoft.IdentityModel (8.12.1 to 8.25.0) throws a NullReferenceException here, from comparing the kid
                // of the token with the key that has none. The token is still rejected; it is just not an IdTokenValidationException.
                await Assert.ThrowsAnyAsync<Exception>(() => Validate(layout, token));
                return;
            }

            var ex = await Assert.ThrowsAsync<IdTokenValidationException>(() => Validate(layout, token));
            Assert.Equal("Invalid token signature.", ex.Message);
        }

        [Theory]
        [MemberData(nameof(Layouts))]
        public async Task RejectsTamperedRs256TokenWithoutKid(string layout)
        {
            var token = Tamper(Rs256Token(withKid: false));

            // Without a kid, Microsoft.IdentityModel reports that no key matched.
            var ex = await Assert.ThrowsAsync<IdTokenValidationException>(() => Validate(layout, token));
            Assert.Equal("Could not find a public key for Key ID (kid) \"\".", ex.Message);
        }

        private static Task Validate(string layout, string token)
        {
            var handler = new FakeTenantHandler(Jwks(layout));
            var requirements = new IdTokenRequirements(Issuer, Audience, TimeSpan.FromMinutes(1));

            return new IdTokenValidator(handler).AssertTokenMeetsRequirements(requirements, token);
        }

        private static string Jwks(string layout)
        {
            var parameters = Rsa.ExportParameters(false);
            var rsaKey = new Dictionary<string, object>
            {
                ["kty"] = "RSA", ["use"] = "sig", ["alg"] = "RS256", ["kid"] = RsaKeyId,
                ["n"] = Base64UrlEncoder.Encode(parameters.Modulus), ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
            };
            var akpKey = new Dictionary<string, object>
            {
                ["kty"] = "AKP", ["use"] = "sig", ["alg"] = "ML-DSA-65", ["kid"] = "mldsa1",
                ["pub"] = Base64UrlEncoder.Encode(AkpPublicKey),
            };
            var akpKeyWithoutKid = new Dictionary<string, object>
            {
                ["kty"] = "AKP", ["use"] = "sig", ["alg"] = "ML-DSA-65",
                ["pub"] = Base64UrlEncoder.Encode(AkpPublicKey),
            };
            var unknownKey = new Dictionary<string, object>
            {
                ["kty"] = "XYZ", ["use"] = "sig", ["alg"] = "FOO", ["kid"] = "unknown1",
            };

            var keys = layout.Split(',').Select(name => name switch
            {
                "rsa" => rsaKey,
                "akp" => akpKey,
                "akp-no-kid" => akpKeyWithoutKid,
                _ => unknownKey,
            }).ToList();

            return JsonSerializer.Serialize(new { keys });
        }

        private static byte[] CreateAkpPublicKey()
        {
            if (MLDsa.IsSupported)
            {
                using var key = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
                return key.ExportMLDsaPublicKey();
            }

            // Not a real public key: the runtime cannot load it, which is the case this runtime has to tolerate.
            return new byte[1952];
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

        private sealed class FakeTenantHandler : HttpMessageHandler
        {
            private readonly string jwks;

            public FakeTenantHandler(string jwks)
            {
                this.jwks = jwks;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string body = request.RequestUri.AbsolutePath switch
                {
                    "/.well-known/openid-configuration" => JsonSerializer.Serialize(new { issuer = Issuer, jwks_uri = Issuer + ".well-known/jwks.json" }),
                    "/.well-known/jwks.json" => jwks,
                    _ => null,
                };

                return Task.FromResult(body == null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
