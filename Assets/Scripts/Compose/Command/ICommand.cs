using System;
using System.Collections.Generic;
using System.Linq;
using Arcade.Gameplay.Chart;

namespace Arcade.Compose.Command
{
	public interface ICommand
	{
		string Name
		{
			get;
		}
		void Do();
		void Undo();
	}
    // Conservative retained-data accounting, not a heap profiler. It deliberately excludes
    // live renderer/Unity assets shared with the chart and counts owned snapshots/arrays.
    internal interface ICommandMemoryCost { long EstimatedBytes { get; } }
    internal static class CommandMemory
    {
        internal static long Estimate(ICommand command) => command is ICommandMemoryCost cost ? cost.EstimatedBytes : 1024;
        internal static long Estimate(ArcEvent note)
        {
            if (note == null) return 0;
            long bytes = 512;
            if (note is ArcLongNote hold) bytes += 4L * hold.JudgeTimings.Capacity + (hold.DenseJudgements != null ? 64 : 0);
            if (note is ArcArc arc)
                bytes += 8L * arc.ArcTaps.Capacity + arc.ArcTaps.Sum(tap => Estimate(tap)) + 2L * (arc.Effect?.Length ?? 0);
            if (note is ArcSceneControl control)
                bytes += 128L * (control.RawParams?.Count ?? 0) + 2L * (control.RawType?.Length ?? 0);
            return bytes;
        }
    }
	public class BatchCommand : ICommand, ICommandMemoryCost
	{
		public string Name { get; private set; }
		private readonly ICommand[] commands = null;
        internal System.Collections.Generic.IReadOnlyList<ICommand> Children => commands;
        long ICommandMemoryCost.EstimatedBytes => 64 + 8L * commands.Length + commands.Sum(CommandMemory.Estimate);
		public BatchCommand(ICommand[] commands, string description)
		{
			this.commands = commands;
			Name = description;
		}
		public void Do() => Apply(false);
		public void Undo() => Apply(true);

		// Only completed children are inverted. A rejected command has not applied its change.
		private void Apply(bool undo)
		{
			int step = undo ? -1 : 1, start = undo ? commands.Length - 1 : 0;
			int end = undo ? -1 : commands.Length, i = start;
			try
			{
				for (; i != end; i += step)
				{
					if (undo) commands[i].Undo();
					else commands[i].Do();
				}
			}
			catch (Exception failure)
			{
				List<Exception> failures = null;
				for (; i != start;)
				{
					i -= step;
					try
					{
						if (undo) commands[i].Do();
						else commands[i].Undo();
					}
					catch (Exception rollbackFailure)
					{
						(failures ??= new List<Exception> { failure }).Add(rollbackFailure);
					}
				}
				// Surface both errors if an inverse itself is broken; never report a clean rollback.
				if (failures != null) throw new AggregateException("批量操作恢复失败：" + Name, failures);
				throw;
			}
		}
	}
}
