FROM node:24-alpine AS web
WORKDIR /web
COPY apps/web/package.json apps/web/package-lock.json ./
RUN npm ci
COPY apps/web/ .
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY apps/api/PdfTranslator.Domain/*.csproj apps/api/PdfTranslator.Domain/
COPY apps/api/PdfTranslator.Application/*.csproj apps/api/PdfTranslator.Application/
COPY apps/api/PdfTranslator.Infrastructure/*.csproj apps/api/PdfTranslator.Infrastructure/
COPY apps/api/PdfTranslator.Api/*.csproj apps/api/PdfTranslator.Api/
RUN dotnet restore apps/api/PdfTranslator.Api
COPY apps/api/ apps/api/
RUN dotnet publish apps/api/PdfTranslator.Api -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# libgssapi: Npgsql tenta carregar o Kerberos na inicialização; sem ele, loga erro (inofensivo, mas confuso).
# tesseract: OCR de páginas escaneadas (PdfReader.Ocr.cs, idiomas eng+por+spa). fonts-liberation: serifa e mono do PdfWriter.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
        tesseract-ocr tesseract-ocr-eng tesseract-ocr-por tesseract-ocr-spa fonts-liberation \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "PdfTranslator.dll"]
