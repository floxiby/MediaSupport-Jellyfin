# Media Support 0.6.1 TEST

Fusion de Content Requests et Media Issue Reporter. Plugin Jellyfin en français, développé par floxiby pour **Jellyfin Server 12.4.0 / .NET 10**. Aucun téléchargement, aucune modification de fichier ou de métadonnée de la médiathèque.

## Télécharger / installer depuis Jellyfin

Version de test 0.6.1, ABI 12.4.0.0. La version a passé les tests automatisés, mais reste à valider sur un serveur réel.

- [ZIP d'installation](https://raw.githubusercontent.com/floxiby/MediaSupport-Jellyfin/main/dist/MediaSupport-0.6.1-TEST.zip)
- [Versions GitHub](https://github.com/floxiby/MediaSupport-Jellyfin/releases)
- Catalogue Jellyfin : ajouter l'URL suivante dans **Tableau de bord > Extensions > Dépôts** :

```text
https://raw.githubusercontent.com/floxiby/MediaSupport-Jellyfin/main/manifest.json
```

Installer les prérequis mentionnés ci-dessous avant Media Support. Redémarrer le serveur après installation.

Code source sous licence GPL-3.0 (voir [LICENSE](LICENSE)).

## Installation / mise à jour (Windows)

1. Installer les versions compatibles Jellyfin 12.4 de **Plugin Pages 3.x**, avec File Transformation, et **JavaScript Injector 4.x**. Le script de signalement est automatiquement enregistré auprès de JavaScript Injector par son interface publique `PluginInterface.RegisterScript(JObject)`.
2. Arrêter Jellyfin (service/application serveur).
3. Sauvegarder l'ancien dossier de plugin hors du répertoire des plugins. Retirer l'ancienne version Media Support (ou Content Requests) de ce répertoire : Media Support conserve le même GUID, les deux ne doivent pas coexister. Ne pas supprimer les données de l'ancien plugin.
4. Dans `C:\ProgramData\Jellyfin\Server\plugins`, créer `MediaSupport_0.6.1.0` et y extraire le ZIP d'installation (DLL, meta.json et thumb.png). Le fichier JS inclus sert de secours si l'enregistrement automatique échoue.
5. Relancer Jellyfin et rafraîchir le navigateur (Ctrl+F5). Vérifier que les menus « Demande de contenu » et « Signalements » sont disponibles, et que JavaScript Injector affiche le script « Media Support : signalements ». Si l'enregistrement automatique échoue, vérifier les journaux et la version de JavaScript Injector. En dernier recours, créer une entrée de script authentifiée dans JavaScript Injector et coller le contenu de `media-support.js`. Ne pas activer les deux copies. Le script chargé en 0.6.1 expose `window.__mediaSupportVersion` (valeur `0.6.1`) pour diagnostiquer un cache ou une ancienne injection. Si une ancienne version du script avait été injectée manuellement, la remplacer ou la désactiver.
6. Dans Tableau de bord > Extensions > Media Support > Configuration, renseigner au besoin la [clé OMDb](https://www.omdbapi.com/apikey.aspx) et le [jeton TMDB](https://www.themoviedb.org/settings/api). Les paramètres déjà enregistrés sont conservés.

Le GUID du plugin, les anciens chemins d'API `/ContentRequests`, et le dossier de données `ContentRequests` restent inchangés. Le changement de nom n'impose aucune migration manuelle.

## Demande de contenu

- Un seul champ de recherche. Les services IMDb (via OMDb) et TMDB configurés sont interrogés en parallèle. Les résultats des deux sources sont fusionnés ; leurs identifiants sont rapprochés, en consultant les external IDs de TMDB lorsque nécessaire. Un titre, une année et un type communs servent de secours uniquement pour une correspondance unique et sans identifiants contradictoires. Les titres traduits sont rapprochés par ID, lorsque disponible. Les cas impossibles à identifier avec certitude restent séparés.
- Conservation des résultats d'une source absents de l'autre, y compris si l'une ne répond pas. Les recherches sont limitées aux premières pages des fournisseurs, comme précédemment. L'enrichissement des identifiants a un budget de huit secondes pour éviter un blocage prolongé ; une source indisponible ou des identifiants absents peuvent laisser subsister des doublons ambigus. Les résultats numériques TMDB sont pris en charge ; OMDb recherche aussi le titre numérique.
- Catégories configurables, saisie manuelle, prévention des doublons avec les demandes et la médiathèque, votes, statuts, détection de disponibilités et archives identiques à la version précédente.
- Les cartes de demandes présentent les liens IMDb et TMDB lorsque les identifiants sont enregistrés ; les liens s’ouvrent dans un nouvel onglet. Aucun lien approximatif n’est créé sans identifiant. Les demandes sont anonymes vis-à-vis des autres utilisateurs. L'administration conserve les détails, le traitement et les statistiques réservées aux administrateurs.
- OMDb est un service indépendant et non l'API officielle d'IMDb. Il requiert une clé distincte. Les résultats TMDB utilisent la langue configurée et les affiches TMDB sont privilégiées quand disponibles. Les affiches OMDb sont limitées aux domaines HTTPS autorisés.
- La saisie manuelle reste disponible sans clé API ; les livres et contenus non répertoriés peuvent être proposés ainsi. Les deux services externes sont uniquement utilisés par le module de demandes.

## Signalements

- Accessible à tous les utilisateurs connectés. Depuis « Signalements », possibilité de signaler un problème global non rattaché à un média. Depuis le menu « trois points » d’une fiche Jellyfin, « Signaler un problème ». Aucun bouton pendant la lecture.
- Titre et explication uniquement. Le plugin conserve l’auteur authentifié, la date, le contenu et l’appareil/client lorsqu’ils sont disponibles pour cette session. Les pistes audio, sous-titres, timecode et mode de lecture ne sont plus collectés ni affichés. Les anciennes propriétés sont ignorées et disparaissent lors de la prochaine écriture du fichier. Le formulaire de fiche reste centré et défilable. Les entrées du menu sont restaurées sans doublons. Aucun service externe pour les signalements.
- Avertissement discret juste avant les pistes de lecture (ou avant les informations de fiche si la zone des pistes est absente). Nombre de signalements et statut prioritaire : Ouvert > En cours > En attente d'infos > Résolu. Pour les épisodes, propagation à la saison et la série avec « Saison X - Épisode Y ». Aucun auteur, titre, chemin ou détail exposé à un utilisateur non administrateur.
- Rejet : disparition immédiate du message. Résolution : affichage conservé 12 jours par défaut, durée réglable de 0 à 365 jours. Masquage administratif : message masqué immédiatement lors de l'actualisation. Les avertissements sont actualisés à la navigation et toutes les 30 secondes.
- Les signalements sont regroupés par contenu dans la page administrative, mais restent des objets indépendants. Statuts Ouvert, En cours, En attente d'infos, Résolu, Rejeté ; historique des résolus/rejetés. Dans la même page « Signalements », la section « Mes signalements » liste les signalements globaux et ceux associés à un média, avec statut et date. L’auteur peut modifier le titre et l’explication sans altérer le statut ou le contexte initial, ou supprimer définitivement son signalement (y compris de l’historique), après confirmation. Pas de note, pas de notification, pas de journal des changements de statut, pas d'export ni de purge automatique. La suppression manuelle est confirmée.
- Statistiques dédiées : total, statuts, masqués, contenus absents, types de médias, utilisateurs, six derniers mois et contenus les plus signalés. Aucun délai moyen de résolution. Toutes les lignes encore enregistrées, historique inclus.
- La photographie originale conserve titre, année, type, IDs externes, ID Jellyfin, série/saison/épisode, chemin et empreinte légère du fichier (taille et date de modification quand accessibles). Le signalement global n'a pas de photographie média.
- Un contenu absent reste visible dans l'administration. Toutes les cinq minutes, ou sur demande via « Vérifier les nouvelles versions », le plugin vérifie l'item lié. Si l'ID disparaît, le rattachement se fait seulement vers un candidat unique de même type avec identifiants externes compatibles. Pour les saisons et épisodes, les identifiants de série et la numérotation permettent aussi le rapprochement. En cas d'ambiguïté ou d'absence d'identifiant, l'administrateur peut rechercher un média et rattacher manuellement. Le statut reste inchangé. Le remplacement sous le même ID est détecté par le changement de chemin, taille ou date de modification. Un remplacement ayant exactement les mêmes attributs ne peut pas être détecté sans lire/hacher l'intégralité du fichier (non effectué).
- Aucun accès/modification de fichiers vidéo sauf lecture des attributs de fichier, aucun appel de rafraîchissement ou de suppression Jellyfin. Tous les contrôles d'administration sont effectués côté serveur.

## Stockage et confidentialité

Sous le DataPath de Jellyfin, le dossier `ContentRequests` contient :
- `requests.json` : anciennes demandes, votes, catégories, configuration et clés API (structure compatible 0.2.0).
- `issues.json` : signalements, contexte, historique des objets et durée d'affichage.
- Fichiers `.bak` : versions précédentes créées lors de l'écriture atomique.

Protéger le dossier via les droits Windows. Dans la configuration de Media Support, onglet Sauvegarde : exporter un JSON commun aux demandes et aux signalements, puis restaurer ce même format après confirmation. Les clés API ne sont pas exportées et les clés présentes sur le serveur sont conservées. La restauration remplace les données et paramètres ; exporter une sauvegarde au préalable. Chaque fichier est écrit atomiquement et une erreur normale sur le second fichier déclenche un retour en arrière du premier ; une interruption brutale entre les deux écritures n’est pas une transaction atomique globale. L’ancien endpoint d’export des demandes reste disponible par compatibilité. Pour une sauvegarde complète avec les clés, arrêter Jellyfin et copier le dossier de données dans un emplacement sécurisé.

## Configuration administrateur
- Général : catégories, sources IMDb et TMDB, détection automatique, durée des avertissements après résolution.
- Statistiques : demandes et signalements, chargés indépendamment sans dépendre de l’accès aux listes de traitement. Les anciennes pages conservent leurs statistiques pour compatibilité.
- Diagnostic : enregistrement Plugin Pages et JavaScript Injector au démarrage, version du script sur le client courant, statut des clés API et test de connexion explicite, dernière analyse réussie depuis le démarrage.
- Sauvegarde : export et restauration des données, réservés aux administrateurs.

## Compilation et validation

```powershell
dotnet restore
dotnet build -c Release
dotnet run --project tests/ContentRequests.Tests.csproj -c Release
```

Tests de l'interface : `npm install --no-save jsdom`, puis `node tests/ui.test.cjs`. La DLL compilée cible les packages Jellyfin 12.4.0 et .NET 10 ; aucun DLL Jellyfin supplémentaire n'est distribué. Les scripts sont intégrés dans la DLL.

Les tests de cette version simulent les services Jellyfin, OMDb et TMDB et le DOM du client web. Le contrat des API serveur a été vérifié en compilant contre les packages 12.4.0 ; le contrat JavaScript Injector et les classes natives de fiche/actionSheet ont été vérifiés dans leurs sources publiques. Le client web réel, les permissions, le centrage du formulaire et la présentation de l'avertissement doivent être validés sur ton installation 12.4, ainsi que l'enregistrement de Plugin Pages/JavaScript Injector et les requêtes réelles avec tes clés. Les clients natifs non web (TV, applications mobiles) ne bénéficient pas nécessairement des extensions de l'interface web.

## Crédits

Jellyfin : https://jellyfin.org
Plugin Pages : https://github.com/IAmParadox27/jellyfin-plugin-pages
JavaScript Injector : https://github.com/n00bcodr/Jellyfin-JavaScript-Injector
OMDb (The Open Movie Database) : https://www.omdbapi.com/
TMDB: This product uses the TMDB API but is not endorsed or certified by TMDB.

## Corrections 0.4.1
- Navigation sans effacement pendant les actualisations des demandes et signalements.
- Statistiques chargées dans leur zone dédiée, cartes ouvertes conservées après mise à jour.
- Les champs de clés API affichent un masque indicatif quand une valeur est enregistrée, sans exposer ou renvoyer le secret.

## Nouveautés 0.5.0

- Les demandes classiques concernent un contenu absent (MULTI sous-entendu).
- « Demander une langue » depuis la liste ou le menu contextuel d’une fiche vidéo : audio ou sous-titres, langue précise, film, série, saison ou épisode.
- Vérification des pistes déclarées par Jellyfin, toutes versions accessibles, sur les épisodes existants. La VO est indiquée si les métadonnées Jellyfin la renseignent.
- Détection et vote des doublons actifs, y compris les demandes de niveau parent qui couvrent un épisode.
- Détection automatique de disponibilité selon les réglages existants. Aucun changement de média ni autre plugin nécessaire.
- Historique et données 0.4.1 conservés. Statistiques par type de demande.

La détection repose sur les langues déclarées par Jellyfin : une piste mal renseignée ou non analysée ne peut pas être identifiée avec certitude.

## Corrections 0.5.1

- Choix audio et sous-titres limité au français, à l’anglais et à la VO si connue. Les langues identiques sont fusionnées (ex. Anglais (VO)). Si la VO est inconnue, seuls le français et l’anglais sont proposés. Les demandes historiques restent intactes.
- Les demandes de langue et la recherche locale utilisent les affiches Jellyfin accessibles à l’utilisateur, y compris les demandes déjà enregistrées. Les épisodes utilisent en priorité l’affiche de leur série ; les saisons utilisent leur affiche avec repli sur la série. Si aucune affiche n’est accessible, l’icône générique reste affichée.

## Améliorations techniques 0.6.0

- Cache mémoire séparé IMDb/OMDb et TMDB, 10 minutes, 256 réponses par fournisseur au maximum, clé de cache liée à la configuration et à la requête ; les erreurs ne sont pas mémorisées. Le test de connexion contourne le cache.
- Analyse des pistes et des versions mutualisée pendant chaque vérification automatique, par utilisateur et contenu, sans conserver d’anciennes permissions entre deux analyses. Les nouvelles demandes sont toujours contrôlées directement.
- Mise à jour ciblée des cartes : votes, suppressions et statuts des demandes sont actualisés à partir de la réponse du serveur sans recharger la liste complète ; les cartes inchangées restent dans le DOM, y compris les signalements personnels.
- JavaScript des deux pages séparé de leur HTML dans les sources, recomposé en mémoire pour Plugin Pages sans dépendance de chargement externe.
- Contrôle d’intégrité non destructif toutes les heures et à la demande dans Diagnostic ; validation du JSON, cohérence avec les données chargées et règles de sauvegarde. Aucun fichier n’est corrigé ou purgé automatiquement. Les analyses automatiques sont suspendues lorsqu’un contrôle périodique signale une incohérence, jusqu’au contrôle périodique suivant réussi.
- API HTTP versionnée de création de demandes depuis les autres plugins : voir INTEGRATION.md.


## Stabilisation technique 0.6.1

- Stockage JSON commun, copies isolées en mémoire et contrôle d'intégrité avant écriture ; une restauration explicite reste possible. Si un fichier altéré est remplacé, il est conservé sous un nom `.damaged-…`.
- Requêtes de bibliothèque mutualisées pendant chaque analyse ; rapprochement des signalements de même identité mutualisé.
- Enrichissement TMDB limité aux correspondances plausibles (type, année proche ou titre), sans supprimer de résultats uniques.
- Contrôles de session mutualisés, données administrateur renvoyées dans la réponse du tableau uniquement aux administrateurs et réduction des événements DOM inutiles.
- Schéma de stockage et API d'intégration v1 inchangés. Aucun changement de fonctionnalité ou de présentation prévu.
- Un fichier JSON illisible au démarrage nécessite toujours une intervention sur les fichiers avant le redémarrage. Conserver une sauvegarde externe.
- Les deux fichiers restent écrits atomiquement séparément : la restauration combinée tente un retour arrière si la seconde écriture échoue, mais n'est pas une transaction de base de données.
- Une modification manuelle d'un JSON pendant le fonctionnement, même uniquement de formatage, est considérée comme une altération. Le contrôle utilise une empreinte du fichier, pas seulement la validité JSON.
