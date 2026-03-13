# Chemical Emulation Framework

This project aims to simulate the pharmacokinetics (PK) and pharmacodynamics (PD) of chemical compounds in the human body. It includes a neural-style effect model to emulate downstream effects and persistence.

## Project Structure
- **CoreSimulation**: Contains the main simulation engine.
- **Models**: Defines compounds, body models, and neural effect models.
- **Utilities**: Provides data export and helper functions.
- **Experiments**: Scripts for running batch simulations and parameter sweeps.

## Getting Started
1. Clone the repository.
2. Open the solution in Visual Studio.
3. Build and run the project to see the example simulation.

## Future Work
- Add more detailed receptor models.
- Train effect models using real-world datasets.
- Optimize for performance and scalability.

## Usage Examples

- Demo run (writes `simulation_output.csv` to the current directory):
  ```bash
  dotnet run --project ./CHEMICALEMULATION.csproj
  ```

- Parameter sweep (built-in sample):
  ```bash
  dotnet run --project ./CHEMICALEMULATION.csproj -- sweep
  ```

- Parameter sweep from JSON config file:
  ```bash
  dotnet run --project ./CHEMICALEMULATION.csproj -- --config ./experiments_config.json
  ```

Generated outputs are CSV files and a `combined_summary.csv` in the configured `OutputDirectory`.