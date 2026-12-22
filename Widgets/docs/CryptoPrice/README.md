# Precio de criptomonedas

Muestra el precio al contado en USDT de la criptomoneda seleccionada y su variación acumulada en las últimas 24 horas. El detalle incluye el mínimo, el máximo y el volumen del mismo período.

En la **Biblioteca de widgets**, abre el engranaje de **Precio de criptomonedas** para elegir **Criptomoneda** y **Actualizar cada**. La configuración inicial selecciona Bitcoin y consulta cada 5 minutos. Los intervalos disponibles son 1, 5 y 15 minutos.

La implementación usa Binance Spot. Si falla una consulta, la ficha puede mostrar la última cotización obtenida para ese activo con un aviso en el detalle. Si aún no hay una cotización, muestra `—`.

**Identificador** `crypto-price` · [Código fuente](../../CryptoPrice.cs)
