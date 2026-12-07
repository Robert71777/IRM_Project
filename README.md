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