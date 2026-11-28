# Virtual resources and software templates

The [sample paper](../examples/demo.json) contains a complete exam. An exam-level `Templates` array supplies commands to every question. A question can add its own commands under `Initial.Templates`. Put any required inputs in the question's `Initial.Files`. Each question retains its own virtual files and processes. Use the [exam schema](../examples/exam.schema.json), [software template schema](../examples/software-template.schema.json) and [sample templates](../examples/templates) when authoring JSON. Both schema versions are 1.

## Shared Linux settings

Set the shared machine, files and environment in **Exam details**. A question can override the machine, individual file paths or environment names. In JSON use `GlobalMachine`, `MachineOverrides`, `GlobalFiles` and `GlobalEnv`. In the demo, run `cat /course/README.txt` or `echo "$COURSE_DIR"` in any question. The second question has its own GPU machine. For a shorter registration form, use [the two-field example](../examples/fields-minimal.json).

## Define a command

Use the quick command editor to set a name, terminal output and optional virtual output file. The parent directory must exist. The full editor supports arguments, rules and side effects.

| Property | Behavior |
| --- | --- |
| Name, Aliases | Case-sensitive command names. Each must be distinct from built-ins and other template names. |
| Arguments | Give each argument a unique Id. Kind is positional (default), option or switch. Positional arguments follow declaration order. |
| Flags | Equivalent spellings such as `-o` and `--output`. Value options accept a separate token or `--output=value`. The last repeated option wins. After `--` all words are positional. |
| Required, Default, Choices | A required argument must be provided. Optional values can have defaults and allowed choices. A switch expands to true or false. |
| Help, Version, UsageError | A lone `-h` or `--help` displays configured help. A lone `--version` displays the configured version. Invalid arguments return status 2 with a usage diagnostic. |
| Rules | The first rule whose conditions all match is executed. Put an unconditional fallback last. Output and Error write to their respective streams. ExitCode defaults to zero. |
| NoMatchError, NoMatchExitCode | Returned when no rule matches. The default status is 1. |

Use `{{argumentId}}`, `{{cwd}}` and `{{host}}` in output, conditions and effects. Substitution occurs once. With `EnablePlaceholderFilters: true`, `{{input|basename:.fastq.gz,.fq.gz,.fastq,.fq}}` strips the directory and matching suffix. Use `{{input|html}}` to escape input for HTML.

Conditions include `equals` (case-sensitive Value and Expected), `present` (argument explicitly supplied), `path-exists`, `file-exists`, `directory-exists`, `file-readable`, `gpu-exists` (physical device), and `gpu-visible` (logical device after CUDA visibility mapping). Use `Negate` to invert a condition.

```json
{"When":[{"Kind":"file-exists","Value":"{{input}}","Negate":true}],"Error":"Missing input: {{input}}\n","ExitCode":1}
```

A successful rule can run effects in order. `mkdir` creates one directory, `write-file` creates or replaces a file, and `start-process` creates a virtual process. `Pid: 0` allocates the next PID. Set either a physical GpuIndex on the process or VisibleGpuIndex on the effect. If an effect fails, the rule rolls back all its effects and returns status 1. The [FastQC example](../examples/templates/fastqc.json) creates a simulated per-sample HTML report. In the third demo question create the output directory, then run FastQC on each virtual FASTQ input.

## Machines

Copy the [lab node example](../examples/machines/lab-node.json) to `Initial.Machine` or configure it in the teacher workbench. Sockets, cores per socket and threads per core determine logical CPU count. Memory and disk capacities are in MiB. File changes and moves affect reported disk use. GPU usage includes reserved memory and the memory used by its virtual processes. Driver and toolkit versions are distinct.

Inspect resources with `lscpu`, `nproc`, `df`, `lsblk`, `du`, `ps aux`, `top`, `nvidia-smi` and `nvcc --version`. Use `q` or Ctrl+C to leave a monitor. Killing a killable process releases its resources. `CUDA_VISIBLE_DEVICES` accepts physical indices or UUIDs and determines the numbering seen by a simulated CUDA program. A blank value or `-1` hides all devices.
