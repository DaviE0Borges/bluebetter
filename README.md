# App de bandeja — Bluetooth e áudio (nome a definir)

Plano completo em [PLANO.md](PLANO.md).

## Status: M0 (protótipo)

Protótipo de linha de comando em `spike/Spike.Cli`, para provar as APIs arriscadas antes de qualquer interface.

```console
dotnet run --project spike/Spike.Cli -- bt list
dotnet run --project spike/Spike.Cli -- bt disconnect <nome|endereço>
dotnet run --project spike/Spike.Cli -- bt connect <nome|endereço> [--timeout <segundos>]
```

As APIs do Windows (interfaces COM, GUIDs, constantes) são geradas pelo [CsWin32](https://github.com/microsoft/CsWin32) a partir de `spike/Spike.Cli/NativeMethods.txt`; nada é escrito à mão.

### Resultados por dispositivo

| Dispositivo | Transporte | `bt list` | Conectar/desconectar | Bateria | Áudio padrão |
|---|---|---|---|---|---|
| EDIFIER W800BT (fone) | clássico | ✅ | — | — | — |
| JBL Flip 4 (caixa) | clássico | ✅ (tipo vem como "Miscellaneous") | driver aceita o comando ✅; falta testar com a caixa ligada | — | — |
| G3PRO Mouse | BLE | ✅ | — | — | n/a |
| Controle (PS5) | — | não pareado no momento do teste | — | — | n/a |

### Observações

- **Pareamentos fantasmas já apareceram:** 3× "EDIFIER BLE" com endereços aleatórios e 2× "EDIFIER W800BT" com MACs diferentes. Bons casos de teste para o `cleanup list`.
- O tipo do dispositivo (Class of Device) depende do que o fabricante informa: a JBL se declara "Miscellaneous". A interface não pode depender só disso para escolher o ícone.
