# Media Support — contrat d’intégration HTTP v1

Pour Jellyfin 12.4, Media Support 0.6.0 et plus.

## Principe

Depuis Collection Completer ou un autre plugin doté de son interface Web, l’utilisateur peut envoyer une demande de contenu absent directement, sans changer de page. La demande appartient à l’utilisateur connecté. Le plugin appelant doit transmettre le jeton de session Jellyfin de cet utilisateur ; une clé API serveur n’est pas acceptée, et il n’est pas possible d’usurper un autre compte. Aucun accès aux clés IMDb/TMDB n’est nécessaire.

## Découverte

`GET /MediaSupport/integration/v1`

Réponse 200 : version du contrat et catégories actives compatibles avec les films ou séries. En cas de 404, Media Support n’est pas installé ou la version ne fournit pas ce contrat.

## Création

`POST /MediaSupport/integration/v1/requests`
`Content-Type: application/json`
`Authorization: MediaBrowser Token="<jeton de session Jellyfin>"`

Exemple de corps :

```json
{
  "kind": "movie",
  "tmdbId": "123456",
  "title": "Titre du film",
  "year": 2025
}
```

| Champ | Règle |
|---|---|
| kind | `movie` (par défaut) ou `tv` |
| tmdbId | Identifiant numérique sous forme de chaîne, ou omis si IMDb fourni |
| imdbId | Identifiant IMDb sous forme de chaîne, ou omis si TMDB fourni |
| title | Titre du contenu ; recommandé |
| year | Année de sortie ; recommandée |
| categoryId | Facultatif ; sélection automatique de Film/Série (ou autre catégorie compatible et active) |

Au moins un identifiant externe est obligatoire. Si le titre ou l’année manque, Media Support tente de récupérer les métadonnées par identifiant exact auprès des services configurés. Si la récupération ne donne pas une correspondance unique, fournir le titre et l’année. Les règles normales de création, de catégorie et de détection de présence s’appliquent.

### Réponses

| HTTP | Résultat |
|---|---|
| 201 | `{"id":"<guid>","status":"pending","created":true}` |
| 400 | Métadonnées/catégorie invalides |
| 401/403 | Session non autorisée |
| 409 | `code: "duplicate"`, `existingId` ; ou `code: "already_available"` |
| 422 | `code: "metadata_required"` ; fournir titre et année |
| 429/502/503/504 | Recherche externe ou service indisponible |

Les erreurs peuvent contenir `error`, `code` et `existingId`. Un doublon n’ajoute pas automatiquement de vote. La demande existante reste inchangée. Si une demande existe, proposer à l’utilisateur de la consulter ou de la soutenir dans Media Support. Une réponse 201 n’approuve pas la demande et ne télécharge aucun contenu. L’API ne modifie pas les médias.

### Exemple JavaScript pour un plugin Web

```js
async function demanderFilm(film) {
  const api = window.ApiClient;
  if (!api?.accessToken?.()) throw Error("Session Jellyfin requise");
  const response = await fetch(api.getUrl("MediaSupport/integration/v1/requests"), {
    method: "POST",
    headers: {
      Authorization: 'MediaBrowser Token="' + api.accessToken() + '"',
      "Content-Type": "application/json",
      Accept: "application/json"
    },
    body: JSON.stringify({
      kind: "movie",
      tmdbId: String(film.tmdbId),
      title: film.title,
      year: film.year
    })
  });
  const result = await response.json().catch(() => ({}));
  if (response.status === 201) return result;
  if (response.status === 409 && result.code === "duplicate")
    return { alreadyRequested: true, id: result.existingId };
  if (response.status === 409 && result.code === "already_available")
    return { alreadyAvailable: true };
  throw Error(result.error || "Erreur Media Support : " + response.status);
}
```

Le plugin appelant doit afficher une action explicite à l’utilisateur avant d’appeler cette opération. Aucune modification du plugin appelant n’est réalisée par Media Support.
