using Newtonsoft.Json.Linq;
using Puniemu.Src.Server.GameServer.DataClasses;
using System.Security.Cryptography;
using System.Text;

namespace Puniemu.Src.Server.Admin
{
    /// <summary>
    /// Route d'administration : POST /admin/setUserData
    /// Corps JSON : { "key": "...", "characterId": "code ami", "ymoney": 5000, "hitodama": 10, ... }
    /// - "key" doit être égal à AdminKey (appsettings.json ou variable d'environnement AdminKey).
    /// - Si aucun champ à modifier n'est envoyé, la route renvoie seulement les valeurs actuelles.
    /// Si AdminKey est vide, la route est désactivée.
    /// </summary>
    public static class AdminHandler
    {
        private const long MaxValue = 999_999_999;

        public static async Task HandleSetUserDataAsync(HttpContext ctx)
        {
            ctx.Response.ContentType = "application/json";

            var config = ctx.RequestServices.GetRequiredService<IConfiguration>();
            var adminKey = config["AdminKey"];
            if (string.IsNullOrEmpty(adminKey))
            {
                await Reply(ctx, 403, false, "Admin désactivé : renseigne AdminKey dans appsettings.json");
                return;
            }

            JObject json;
            try
            {
                using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
                json = JObject.Parse(await reader.ReadToEndAsync());
            }
            catch
            {
                await Reply(ctx, 400, false, "JSON invalide");
                return;
            }

            var key = json["key"]?.ToString() ?? "";
            if (!CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(Encoding.UTF8.GetBytes(key)),
                    SHA256.HashData(Encoding.UTF8.GetBytes(adminKey))))
            {
                await Reply(ctx, 401, false, "Mauvais mot de passe admin");
                return;
            }

            var characterId = json["characterId"]?.ToString()?.Trim();
            if (string.IsNullOrEmpty(characterId))
            {
                await Reply(ctx, 400, false, "characterId (code ami) manquant");
                return;
            }

            try
            {
                var gdkey = await UserDataManager.Logic.UserDataManager.GetGdkeyFromCharacterId(characterId);
                if (string.IsNullOrEmpty(gdkey))
                {
                    await Reply(ctx, 404, false, "Aucun compte avec ce code ami");
                    return;
                }

                var userData = await UserDataManager.Logic.UserDataManager
                    .GetYwpUserAsync<YwpUserData>(gdkey, "ywp_user_data");
                if (userData == null)
                {
                    await Reply(ctx, 404, false, "Données du joueur introuvables");
                    return;
                }

                bool changed = false;
                changed |= TrySet(json, "ymoney", v => userData.YMoney = v);
                changed |= TrySet(json, "hitodama", v => userData.Hitodama = v);
                changed |= TrySet(json, "freeHitodama", v => userData.FreeHitodama = v);
                changed |= TrySet(json, "medalPoint", v => userData.MedalPoint = v);

                if (changed)
                {
                    await UserDataManager.Logic.UserDataManager
                        .SetYwpUserAsync(gdkey, "ywp_user_data", userData);
                }

                var res = new JObject
                {
                    ["ok"] = true,
                    ["changed"] = changed,
                    ["playerName"] = userData.PlayerName,
                    ["ymoney"] = userData.YMoney,
                    ["hitodama"] = userData.Hitodama,
                    ["freeHitodama"] = userData.FreeHitodama,
                    ["medalPoint"] = userData.MedalPoint,
                    ["info"] = changed
                        ? "Modifié. Relance le jeu (ou reconnecte-toi) pour voir le changement."
                        : "Valeurs actuelles (rien modifié)."
                };
                await ctx.Response.WriteAsync(res.ToString(Newtonsoft.Json.Formatting.None));
            }
            catch (Exception ex)
            {
                await Reply(ctx, 500, false, "Erreur serveur : " + ex.Message);
            }
        }

        // Lit un entier dans le JSON, le borne entre 0 et MaxValue et l'applique.
        private static bool TrySet(JObject json, string name, Action<int> apply)
        {
            var token = json[name];
            if (token == null || token.Type == JTokenType.Null) return false;
            if (!long.TryParse(token.ToString(), out var value)) return false;
            if (value < 0) value = 0;
            if (value > MaxValue) value = MaxValue;
            apply((int)value);
            return true;
        }

        private static async Task Reply(HttpContext ctx, int status, bool ok, string message)
        {
            ctx.Response.StatusCode = status;
            var o = new JObject { ["ok"] = ok, ["error"] = message };
            await ctx.Response.WriteAsync(o.ToString(Newtonsoft.Json.Formatting.None));
        }
    }
}
