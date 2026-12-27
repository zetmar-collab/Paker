# Paker 2.4

Polski program do pakowania, rozpakowywania i odzyskiwania plików w Windows x64. Interfejs powstał w C# i WPF.

Wydanie 2.4 nie jest jeszcze opublikowane. Poniższe linki prowadzą do 2.3; wersję 2.4 zbudujesz według sekcji „Budowanie i testy”.

**[Pobierz instalator 2.3](https://github.com/zetmar-collab/Paker/releases/download/v2.3.0/Instalator-Paker.exe)** · [Uruchom bez instalacji](https://github.com/zetmar-collab/Paker/releases/download/v2.3.0/Paker.exe) · [Sumy SHA-256](https://github.com/zetmar-collab/Paker/releases/download/v2.3.0/SHA256SUMS.txt) · [Instrukcja](Instrukcja.txt)

![Tworzenie archiwum w Pakerze](docs/preview.png)

## Pierwsze uruchomienie

1. Zainstaluj [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0) oraz [7-Zip](https://www.7-zip.org/download.html) w wersji 23 lub nowszej.
2. Do tworzenia, edycji i naprawy RAR oraz personalizacji EXE potrzebujesz również [WinRAR](https://www.rarlab.com/download.htm) 7 lub nowszego, zgodnie z licencją producenta.
3. Uruchom instalator albo bezpośrednio plik `Paker.exe`. Instalator tworzy skróty do pakowania i menedżera archiwów na pulpicie oraz skrót w menu Start.
4. W zakładce **Pakery** sprawdź wykryte narzędzia. Paker szuka brakujących programów w katalogach internetowych. Zewnętrzne programy instalujesz osobno.
5. Aby otwierać archiwa dwuklikiem w Pakerze, przejdź do **Ustawienia → Wybierz domyślne formaty**. W Windows wybierz rozszerzenie i zatwierdź Paker. Instalator dodaje program do listy dostępnych aplikacji i zachowuje dotychczasowe wybory.

## Automatyczna kopia 7z

W **Ustawieniach** wybierz folder źródłowy, miejsce kopii i godzinę. Kopia może powstawać codziennie, co tydzień, co miesiąc lub jednorazowo w określonym dniu. Sprawdź najbliższy termin i kliknij **Włącz / zmień termin**.

Jeśli wybierzesz 31. dzień miesiąca, harmonogram pominie krótsze miesiące. Opcja **Ostatni dzień** uwzględnia długość każdego miesiąca. Kopie wymagają zalogowanego użytkownika. Termin pominięty przy wyłączonym komputerze jest nadrabiany, a nieudana kopia kończy się powiadomieniem.

Możesz mieć kilka zadań, każde z własnymi folderami i terminem. Dla zadania ustawisz:

- **Pomiń** — nazwy i wzorce do wykluczenia, np. `node_modules; *.tmp`,
- **Zachowaj ostatnich kopii** — starsze kopie tego zadania są usuwane trwale po udanej kopii (0 zachowuje wszystkie),
- **Szyfruj kopie** — hasło jest przechowywane w ustawieniach zaszyfrowane przez Windows (DPAPI). Zapisz je osobno: na innym koncie lub komputerze nie da się go odczytać z ustawień.

[Podgląd harmonogramu miesięcznego](docs/schedule.png) · [Kopia jednorazowa](docs/once.png)

## Funkcje

- ZIP, 7z, RAR, dzielenie na części i archiwa samorozpakowujące EXE.
- Szyfrowanie AES-256. Do haseł z polskimi znakami wybierz 7z lub standardowy EXE.
- Przeglądanie folderów, wyszukiwanie i testowanie. Edycja pojedynczych nieszyfrowanych ZIP, 7z i RAR z kopią oryginału.
- Konwersja, kolejka operacji, kopie dzienne, tygodniowe, miesięczne lub jednorazowe, opcjonalne menu Eksploratora i ciemny motyw.
- Naprawa RAR oraz odzyskiwanie czytelnych plików z raportem. Odzysk może być częściowy.
- Wypakowanie zaznaczonych elementów i podgląd bezpiecznych typów plików dwuklikiem.
- `tar.gz`, `tar.bz2`, `tar.xz` wypakowywane jednym krokiem; obsługa ISO i CAB przez 7-Zip.
- Znacznik „pobrane z internetu” przechodzi na wypakowane, skonwertowane i odzyskane pliki.
- Powtórzenie i generator hasła, sumy SHA-256, wykluczenia przy pakowaniu.
- „Wypakuj tutaj” w menu Eksploratora; wiele zaznaczonych plików trafia do jednego okna.
- Sprawdzanie aktualizacji na żądanie i dezinstalacja z listy aplikacji Windows.

## Dodatkowe pakery

Profile TAR i 7zG przeszły testy z lokalnymi narzędziami. Profile ARJ, LHA/LZH, ACE, UC2, PKZIP, PKUNZIP i ZIP-NT wymagają zgodnych programów Windows i nie zostały sprawdzone z każdym archiwizatorem. Wtyczki WCX obsługuje Total Commander. Zewnętrzne wypakowywanie ACE, UC2 i PKUNZIP stosuj wyłącznie dla zaufanych archiwów. Limit rozmiaru jest w tych trybach sprawdzany po zapisie.

[Menedżer](docs/manager.png) · [Kreator EXE](docs/creator.png) · [Kolejka](docs/batch.png) · [Pakery](docs/catalog.png) · [Ustawienia](docs/settings.png)

## Budowanie i testy

Na Windows x64 z SDK .NET 10 i PowerShell 7 uruchom z katalogu repozytorium

```powershell
pwsh -File .\build.ps1
```

Skrypt buduje aplikację i instalator, uruchamia testy oraz sprawdza tworzenie skrótów w katalogu tymczasowym. Pełny zestaw testów wymaga standardowych instalacji 7-Zip z 7zG, WinRAR i systemowego tar.exe. Instalator jest kompilowany za pomocą kompilatora .NET Framework 4.x. Wyniki znajdziesz w folderze `wydanie`. Samą aplikację zbudujesz poleceniem `dotnet publish PakerApp/Paker.csproj -c Release -o wydanie`.


