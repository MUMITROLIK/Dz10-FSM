# PR Checklist для FSM-змін

- [ ] JSON-модель валідна і читається runner-ом.
- [ ] Початковий стан існує у списку `states`.
- [ ] Усі термінальні стани існують у списку `states`.
- [ ] Усі `from` та `to` у переходах існують у списку `states`.
- [ ] Усі події переходів існують у списку `events`.
- [ ] Модель детермінована: одна пара `state + event` веде тільки в один цільовий стан.
- [ ] `unknownPolicy` перевірено; будь-яку його зміну позначено як breaking.
- [ ] Додано migration notes для вже існуючих екземплярів процесу.
- [ ] Додано gate status: schema-check, determinism, reference-integrity.
- [ ] Додано generated consistency report: compatibility report, diff report або обидва звіти для порівняння версій.
