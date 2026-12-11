<p align="center">
  <img src="images/branding/SplintIt_Banner_Wide.png" alt="SplintIt VR" width="100%">
</p>

# SplintIt VR

Aplicație VR pentru exersarea construirii unei atele improvizate din obiecte obișnuite, în situații simulate.

- [Tema 5 Main Modules — document Word](docs/Tema-5-SplintIt-VR.docx)
- [Tema 5 — sursa editabilă, journey maps și storyboard](project-definition-2.md)
- [Definiția inițială a proiectului și moodboard](project-definition.md)

Tema 5 descrie versiunea ideală a aplicației și planul de producție a asseturilor. Documentul Word conține sublinierile și highlight-ul galben cerute; lista de asseturi este un checklist de producție, cu elementele intenționat nebifate. Diagramele și schițele sunt păstrate în `images/tema-5/` și incluse în document.

Repo-ul conține în prezent documentația de proiectare. Implementarea Unity urmează separat.

## Progres săptămâna 7:

În această iterație am trecut de la documentația de proiectare la o implementare Unity funcțională. Rezumatul modificărilor:

- **Structura proiectului și fișierele de dezvoltare**: Am adăugat scheletul complet al proiectului Unity — scripturile runtime pentru demo (`SplintBuildController`, `SplintItem`, `SplintTypes`, `PlacementZone`, `RoundTimer`, `SaveSystem`, `Feedback`, `NpcReaction`, `Billboard`, `TrackingGuard`, `ComfortSettings`, `DemoFlow`), scriptul de construire a scenei din editor (`HikingDemoSceneBuilder`), assembly definitions, fișierele `.gitignore`, documentație de setup (`SETUP.md`, `OPEN_IN_UNITY.md`) și scripturi auxiliare de scaffolding.

- **Configurarea Unity XR și rezolvarea erorilor Oculus**: Am adăugat setările complete de proiect Unity (Project/Graphics/Quality/Input settings), configurarea OpenXR și XR Interaction Toolkit (loadere, layere de interacțiune, simulator de dispozitiv XR), pipeline-ul de randare universal (URP) și manifestul de pachete. Am reorganizat scripturile în structura standard `Assets/` și am generat fișierele `.meta` necesare.

- **Corectarea poziției camerei XR**: Am rezolvat problema în care camera pornea sub nivelul solului. `HikingDemoSceneBuilder` setează acum modul de tracking „Floor" pentru XR Origin și aplică un offset de ~1.6 m în editor/simulator. `ComfortSettings` captează înălțimea de bază la pornire și aplică offset-urile de confort (Seated/Height) peste aceasta, astfel încât comutarea setărilor să nu mai coboare camera sub hartă.

yt link:https://youtu.be/X7a8WIioqv4

## Progres săptămâna 8:

Am adăugat o cutscenă de prăbușire a prietenului rănit (ragdoll) la începutul fiecărei runde și interacțiuni de tip poke/push pe corp și pe obiecte. Rezumatul modificărilor:

- **Ragdoll pentru NPC (`RagdollController`)**: Script nou care transformă personajul placeholder gri într-un ragdoll fizic simplu. `HikingDemoSceneBuilder` adaugă acum pe fiecare membru un `Rigidbody`, un collider potrivit formei (capsulă/sferă/box) și un `CharacterJoint` cu limite de rotație. Corpul pornește **kinematic (în picioare)** și intră în fizică doar în timpul cutscenei. Ciclul de viață expus este `StandUp()` → `Collapse(shove)` → `RestInjuredArm()` / `PinInjuredArm()`.

- **Cutscena de prăbușire (`DemoFlow`)**: Am introdus starea nouă `FlowState.Cutscene`. La începutul rundei, panourile de joc sunt ascunse, prietenul stă o clipă în picioare, apoi se prăbușește cu un impuls spre jucător (sunet + haptic), iar după `collapseSeconds` începe construirea atelei. Brațul rănit (antebraț + mână + braț superior) este un ansamblu propriu, fără joint spre tors, astfel încât la prăbușire cade dintr-o bucată; `RestInjuredArm()` îl readuce exact în poziția de splinting și îl fixează (kinematic), ca zonele de plasare, ghost outlines și brațul pe care lucrează jucătorul să rămână aliniate. Restul corpului rămâne prăbușit pe sol.

- **Interacțiuni poke/push (`Pokeable`)**: Script nou atașat pe fiecare membru al NPC-ului și pe fiecare obiect grabbable. Când un interactor XR atinge corpul, acesta este împins dinspre vârful degetului cu un impuls, cu cooldown și feedback ușor (tick + haptic). Obiectele ținute în mână și corpurile fixate/kinematice absorb poke-ul fără să se miște, deci brațul rănit rămâne stabil în timpul splinting-ului.

- **Ajustări `NpcReaction`**: Am adăugat `SetSwayEnabled(bool)` pentru a opri legănarea idle cât timp corpul este un ragdoll activ (fizica preia controlul membrelor) și a o reactiva când NPC-ul revine în picioare.

- **Parametri de reglaj**: durata cutscenei = `DemoFlow.collapseSeconds`; forța căderii = `RagdollController.collapseShove`; forța împingerii membrelor = `Pokeable.pushStrength`. Brațul rănit rămâne gri/placeholder, fără elemente grafice de tip gore.
## Progres săptămâna 9:

Am urmat pașii din prezentarea de la mijlocul semestrului: NPC 3D animat, tutorial, scenarii noi, audio și panic mode, testare, plus o lustruire vizuală completă. Rezumatul modificărilor:

- **Upgrade și randare**: Proiectul este acum pe Unity 6000.6 (XRI 3.6, OpenXR 1.18, XR Hands, ProBuilder, Timeline). Pachetele AR au fost scoase, aplicația este doar VR. Randarea folosește URP cu două profile: `URP_Quest` (fără HDR, umbre simple) pentru nivelurile de calitate mici și `URP_PC` (HDR, umbre moi) pentru cele mari, cu post-processing per scenariu (tonemapping, bloom ușor, corecție de culoare).

- **NPC 3D animat (Mixamo)**: Prietenul rănit este un personaj humanoid riggat, cu animații de stat în picioare ținându-se de braț, așezat și „thumbs up” la final. Ragdoll-ul rulează pe oasele scheletului: prietenul cade peste buștean, apoi se ridică lin în șezut. Brațul rănit este ținut cu IK, iar `ArmZoneAligner` aliniază zonele de plasare pe antebrațul real.

- **Scenarii noi (Parc și Pană auto)**: Scena este construită dintr-un pipeline comun (`SplintIt > Build All Scenes`). În Parc, prietenul stă pe bancă, iar materialele sunt o scândură, un prosop, un șiret și o curea. La Pană auto, prietenul stă pe marginea portbagajului, iar materialele sunt o revistă rulată, un tricou, o chingă de remorcare și o curea. Fiecare scenariu are distractorii și textele lui (`ScenarioInfo`).

- **Tutorial complet**: O scenă separată cu un braț de antrenament și 10 pași (selectare, apucare, ținere, rotire, două mâini, eliberare, suport, padding, curea, evaluare), cu contur pe obiect, indicator de pas, Repetă și Skip. Tutorialul pornește automat la prima lansare și apare ca buton TUTORIAL în meniu.

- **Audio și panic mode**: Sunetele și ambientul (pădure, parc, drum, muzică de meniu) sunt generate procedural. NPC-ul are replici vocale sincronizate cu subtitrările. Panic mode se activează explicit și are efecte reglabile din pauză: puls, sunet înăbușit, vignetă și mai puține hint-uri. Dacă jucătorul reduce efectele, runda este marcată „asistată” și nu intră în recorduri.

- **Reguli mai realiste pentru suport**: Suportul trebuie așezat de-a lungul antebrațului, de la cot până după încheietură. Dacă este pus de-a curmezișul (peste 35°) sau este prea scurt, se numără greșeală și se întoarce pe masa de pregătire. Am reparat și o problemă prin care obiectele trimise înapoi pe masă rămâneau pe loc.

- **Lustruire vizuală**: Am adăugat teren cu potecă, lac, cer stilizat, munți în ceață și lumină caldă. Obiectele, mesele și bușteanul sunt modele low-poly, iar contururile de ghidaj sunt translucide și pulsează. Interfața are panouri rotunjite, iconițe, stele și stări clare pentru timer.

- **Testare**: 69 de teste automate (EditMode + PlayMode) pentru ordinea pașilor, greșeli, toleranța suportului, fixarea curelelor, stele, timer și salvare (inclusiv fișier corupt). Video-ul demo se poate regenera din `SplintIt > Record Demo Video` (Unity Recorder).

yt link:https://youtu.be/ndC8YEP6fR4
