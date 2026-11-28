# Szperacz — wersja 3.0.0 PRO

**Nazwa programu:** Szperacz PRO  
**Twórca / wydawca:** OGŚ (mcogś & Gemini)  
**Wersja:** 3.0.0 PRO  
**System:** Windows 10 i Windows 11 (x64)

Nowoczesny, dwupanelowy menedżer plików w stylu Total Commandera stworzony w .NET 8.0 WPF.

## Nowości w wydaniu 3.0.0 PRO
1. **Analizator zajętości dysku (`📊 Dysk` / `Ctrl+U`):**
   - Szybkie skanowanie aktywnego katalogu z tabelą największych folderów i plików, udziałem procentowym oraz przejściem do wybranego folderu podwójnym kliknięciem.
2. **Wyszukiwarka duplikatów SHA-256 (`🧬 Duplikaty` / `Ctrl+Shift+D`):**
   - Dwuetapowe wykrywanie identycznych plików (rozmiar + kryptograficzny skrót SHA-256) z bezpiecznym usuwaniem zbędnych kopii do Kosza Windows.
3. **Synchronizacja katalogów (`🔄 Sync` / `Alt+S`):**
   - Porównanie zawartości lewego i prawego panelu z wykrywaniem nowych oraz nowszych plików i synchronizacją jednym kliknięciem.
4. **4 języki interfejsu w locie (PL / EN / DE / LT):**
   - Dodano pełny słownik języka litewskiego (`Strings.lt-LT.xaml`) obok polskiego, angielskiego i niemieckiego.
5. **Wszystkie funkcje serii OGŚ PRO:**
   - Widok miniatur (`🖼️ Miniatury`), lista kompaktowa i szczegóły, szybki podgląd boczny (`Ctrl+Q`), aktywna kolejka I/O z pauzą i anulowaniem, Tarcza bezpieczeństwa (szyfrowanie haseł DPAPI, ochrona Zip-Slip, skaner zagrożeń, Anti-Tamper SHA-256), klient FTP (`Ctrl+F`), motyw jasny/ciemny (`Ctrl+L`) oraz precyzyjny zrzut obszaru ekranu (`Ctrl+P`).

## Budowanie instalatora
W katalogu głównym projektu uruchom w PowerShellu:
```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
Unblock-File .\build-installer.ps1
.\build-installer.ps1
```
Gotowy instalator `Szperacz-Setup-3.0.0-x64.exe` oraz plik sumy kontrolnej `.sha256` zostaną wygenerowane w folderze `dist`.
