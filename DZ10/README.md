# DZ10: FSM Quality Gates

Проєкт реалізує 5 завдань із `L10-CW.pdf` на C# та JSON FSM DSL.

## Як запускати

```powershell
dotnet run -- task1
dotnet run -- task2
dotnet run -- task3
dotnet run -- single gate1\warehouse-picking.json
dotnet run -- compare gate2\loan-request-v1.json gate2\loan-request-v2.json
```

## Що зроблено

- `gate1`: модель складського комплектування, три незалежні gate-перевірки, фінальний статус `MERGE ALLOWED` або `MERGE BLOCKED`.
- `gate2`: дві версії моделі заявки на кредит, compatibility report, обов'язкове правило `unknownPolicy changed -> BREAKING`.
- `gate3`: дві версії моделі ескалації тікетів, категоризований diff-звіт і розрахунок risk level.
- `gate4`: markdown checklist із 10 пунктів і заповнений приклад застосування.
- `gate5`: єдиний CLI runner з режимами `single` та `compare`.
