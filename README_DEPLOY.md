Deployment
----------

Docker
------

Build and run locally:

```powershell
docker build -t chemical-emulation:latest .
docker run -p 5000:5000 --env CHEMICALEMULATION_JWT_KEY="<key>" chemical-emulation:latest
```

Kubernetes (Helm)
------------------

Install with Helm:

```bash
helm install chemical-emulation ./charts/chart
```

Configure secrets for JWT, API key, and credentials via environment variables in the Helm values file.
