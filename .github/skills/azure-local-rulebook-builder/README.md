# Port an application with GitHub Copilot modernization

This folder holds the **rulebook builder**, a skill that prepares an application for porting from Azure
to Azure Local with [GitHub Copilot modernization](https://learn.microsoft.com/azure/developer/github-copilot-app-modernization/overview).
Each resource guide has **porting skills** in its `skills/` folder, one per alternative, for example
[`resources/storage-account/skills/`](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/storage-account/skills/).

> **Status:** draft. The skills are based on the library's samples and haven't been validated by a
> customer port yet. Review every change they make.

## How the pieces fit

| Piece | What it does | Where it goes in your repository |
|---|---|---|
| Rulebook builder | Finds your Azure dependencies, asks which alternative to use for each, and writes the rulebook | `.github/skills/azure-local-rulebook-builder/` |
| Porting skills | Change the code for one Azure service and one alternative | `.github/skills/<skill-name>/` |
| Rulebook | Tells modernization the target, the rules and which skill to use for each dependency | `.github/modernize/rulebook/`, written by the builder |

Modernization reads the rulebook and the skills in your repository when it plans and runs a migration.
It doesn't offer Azure Local alternatives itself; the builder asks for them first.

## Use it

1. **Install GitHub Copilot modernization** in Copilot CLI:

   ```powershell
   copilot plugin marketplace add microsoft/github-copilot-modernization
   copilot plugin install github-copilot-modernization@github-copilot-modernization
   ```

2. **Copy the skills into your repository**, from a release tag or commit of this library:
   - this folder to `.github/skills/azure-local-rulebook-builder/`;
   - each porting skill you may use, from `resources/<resource>/skills/<skill-name>/` to
     `.github/skills/<skill-name>/`.
3. **Run the rulebook builder** in Copilot chat or Copilot CLI, from your repository:

   ```text
   Build the Azure Local rulebook for this repository.
   ```

   Answer its questions, then review and commit `.github/modernize/rulebook/`. The builder also
   writes `.github/modernize/azure-local-runbook.md`: your checklist with the exact commands for every
   port, in order.
4. **Port one dependency at a time** by following the runbook. For each port it gives the branch to
   create, the modernize prompt, how to check the plan, and how to execute and review it. The first
   port looks like:

   ```powershell
   copilot --agent "github-copilot-modernization:modernize" -p "Migrate Azure Blob Storage to SeaweedFS (S3) for Azure Local"
   ```

   Check that the plan's `tasks.json` names the expected skill, review the plan, then run it. Review the
   changes and the validation report before you merge.
5. **Deploy** with Radius and the [Azure Local Recipe Pack](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipe-packs/azure-local.bicep). See
   [Recipes and Recipe Packs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/docs/recipes-and-recipe-packs.md).

## Known limitations

- Skills must be copied into the repository. Installing them from a plugin hasn't been tested.
- Modernization can still suggest Azure services in its own steps. The rulebook overrides them; review
  each plan.
- The builder can only offer alternatives that have a guide. Other dependencies are listed as gaps.
