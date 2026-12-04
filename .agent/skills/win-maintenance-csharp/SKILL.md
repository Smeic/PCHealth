---
name: win-maintenance-csharp
description: "Estándares de arquitectura, seguridad de Windows, diseño Fluent y accesibilidad para construir una app de mantenimiento de Windows en C# y WinUI 3."
---

# Reglas del proyecto Windows Maintenance App

## 1. Stack y Arquitectura
- Lenguaje C# (.NET 8+), WinUI 3 (Unpackaged) con MVVM (`CommunityToolkit.Mvvm`) e Inyección de Dependencias.
- Toda interacción con el sistema operativo debe ir detrás de interfaces (`ISystemInfoService`, `ISoftwareInventoryService`, `IWindowsUpdateService`, `ICleanupService`) para permitir pruebas con mocks.
- Operaciones de ES, WMI y Windows Update deben ser estrictamente asíncronas (`asyncawait`) con soporte de `CancellationToken` y reporte de progreso (`IProgressT`).

## 2. Reglas de Seguridad de Windows (Críticas)
- Software instalado Leer claves `Uninstall` del Registro (HKLM 64-bit, WOW6432Node 32-bit, HKCU). NUNCA usar WMI `Win32_Product`.
- Perfiles de usuario NUNCA borrar carpetas en `CUsers` con `Directory.Delete`. Usar WMI `Win32_UserProfile` (`DeleteInstance`) o `DeleteProfile` de `userenv.dll`, filtrando siempre `Special = False` y `Loaded = False`.
- Modo seguro Implementar un flag `DryRun` (simulación) en los servicios de limpieza para pruebas y previsualización.
- Registro Guardar logs estructurados de cada acción destructiva o de actualización.

## 3. Diseño y Accesibilidad (Obligatorio)
- Usar controles nativos de Fluent Design (`NavigationView`, `InfoBar`, `ContentDialog`).
- Prohibido hardcodear colores; usar exclusivamente `ThemeResource` para soportar Modo Oscuro y Alto Contraste.
- Todo control interactivo e icono debe incluir `AutomationProperties.Name` y orden de foco lógico por teclado.
- Los estados asíncronos deben anunciarse mediante `AutomationProperties.LiveSetting`.

## 4. Criterio de verificación por módulo
Antes de dar por terminada cualquier tarea
1. Ejecutar `dotnet build` sin errores ni warnings críticos.
2. Ejecutar `dotnet test` asegurando que los tests unitarios con mocks pasan.
3. Revisar los archivos XAML modificados verificando que cumplen la sección 3 (Accesibilidad).